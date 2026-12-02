using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Results;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
    /// <summary>先软取消（会话内部），再撤掉等待中的编译/执行。</summary>
    public async Task CancelAsync()
    {
        StatusText = Loc("Run.Cancelling", "正在取消…");
        _cancellation?.Cancel();
        if (_session is not null)
        {
            await _session.CancelAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    /// <summary>先撤掉当前执行，等它真正退出后再跑一次。</summary>
    public async Task CancelAndRunAsync()
    {
        if (IsRunning)
        {
            await CancelAsync().ConfigureAwait(true);
            // CancelAsync 只是发出请求；RunAsync 的 finally 才是 IsRunning 落点。
            // 最多等 5 秒，宿主无响应时不要把界面卡死。
            for (var attempt = 0; attempt < 250 && IsRunning; attempt++)
            {
                await Task.Delay(20).ConfigureAwait(true);
            }
        }

        await RunAsync().ConfigureAwait(true);
    }

    /// <summary>清空当前结果区（不触发运行）。</summary>
    public void ClearResults()
    {
        lock (_chunkGate)
        {
            _resultChunks.Clear();
        }

        RawHtml.Clear();
        _rawHtmlChars = 0;
        Results.Clear();
        // 槽位落点跟着清空：留着旧引用会让下一次 DumpContainer 刷新去替换一条已经不存在的块。
        _slotItems.Clear();
        _slotHtmlIndex.Clear();
        RaisePropertyChanged(nameof(HasResults));
        RaisePropertyChanged(nameof(ResultCountText));
        RaiseStalenessChanged();
        ForEachOutput(o => o.OnResultsChanged());
    }

    /// <summary>
    /// 嵌套折叠层级：-1 = 全部展开，0-4 = 超过该层的表格折成 <c>类型 {n}</c>。
    /// </summary>
    /// <remarks>
    /// 界面只读这个值来判断菜单勾选态；真正的折叠由内核 <see cref="ResultNesting"/> 做，
    /// 与 WPF 端同一条命令同一套语义。
    /// </remarks>
    public int ResultsNestingLevel
    {
        get => _resultsNestingLevel;
        internal set
        {
            var clamped = ResultNesting.Clamp(value);
            if (clamped == _resultsNestingLevel)
            {
                return;
            }

            _resultsNestingLevel = clamped;
            RaisePropertyChanged(nameof(ResultsNestingLevel));
        }
    }

    /// <summary>
    /// 改层级并就地重排结果区（不重跑查询）。
    /// </summary>
    /// <returns>重排完成的任务：解析放到后台线程跑，成品按「整体替换」回界面线程。</returns>
    /// <remarks>
    /// 重解析要遍历本轮所有块，和结果泵同一条理由不能在界面线程做（大 Dump 会让窗口僵住）。
    /// 期间用户又改了一次层级时以最新一次为准：旧结果直接丢掉，不覆盖新状态。
    /// </remarks>
    public async Task SetResultsNestingLevelAsync(int level)
    {
        var clamped = ResultNesting.Clamp(level);
        if (clamped == _resultsNestingLevel)
        {
            return;
        }

        ResultsNestingLevel = clamped;

        List<ResultChunk> snapshot;
        lock (_chunkGate)
        {
            snapshot = [.. _resultChunks];
        }

        var items = await Task.Run(
            () => snapshot.SelectMany(chunk => ToItems(chunk, clamped)).ToList()).ConfigureAwait(true);

        if (clamped != _resultsNestingLevel)
        {
            // 期间又点了一次：这次的结果已经过期，留给那一次收尾。
            return;
        }

        // 整体替换只发一次 Reset：逐条 Clear+Add 会让绑定的列表在中间态重建 N 次，
        // 期间任何重入（选中项恢复、列宽重算）都会看到「集合已修改」。
        Results.ReplaceAll(items);

        RaisePropertyChanged(nameof(HasResults));
        RaisePropertyChanged(nameof(ResultCountText));
        RaiseStalenessChanged();
        ForEachOutput(o => o.OnResultsChanged());
    }

    /// <summary>给状态栏写一条一次性回执（GC、文件操作等）。</summary>
    public void ReportStatus(string status) => StatusText = status;

    /// <summary>会话侧回填本次下发的 SQL（只有走数据库驱动的查询才会调用）。</summary>
    public void SetExecutedSql(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql) || string.Equals(_executedSql, sql, StringComparison.Ordinal))
        {
            return;
        }

        _executedSql = sql;
        RaisePropertyChanged(nameof(ExecutedSql));
    }

    /// <summary>关窗时释放宿主；本地会话不释放会让编译出的程序集一直被加载。</summary>
    public async ValueTask DisposeSessionAsync()
    {
        _cancellation?.Cancel();
        ForEachOutput(o => o.Ai?.Dispose());
        if (Debug.IsActive)
        {
            await Debug.StopAsync().ConfigureAwait(false);
        }

        // 先摘引用再释放：关窗时「Closing 发起的释放」和「Shutdown 发起的释放」可能撞在一起，
        // 两边都看到非空就会 Dispose 两次（进程隔离下第二次会对着已死的宿主发 RPC）。
        if (Interlocked.Exchange(ref _session, null) is { } session)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>关闭本标签：交给宿主处理（它要重排选中项并保证至少留一个文档）。</summary>
    public async Task CloseAsync()
    {
        if (_onClose is null)
        {
            // 没有宿主时（单测里直接 new 出来的文档）退化成只释放会话。
            await DisposeSessionAsync().ConfigureAwait(true);
            return;
        }

        await _onClose(this).ConfigureAwait(true);
    }

}
