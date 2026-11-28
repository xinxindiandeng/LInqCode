using System.Text;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

public sealed partial class ArcDebugController
{
    /// <summary>监视输入框的内容；回车或点「+」时提交。</summary>
    public string WatchExpression
    {
        get => _watchExpression;
        set
        {
            if (SetProperty(ref _watchExpression, value))
            {
                RaisePropertyChanged(nameof(CanAddWatch));
                AddWatchCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>只要求有内容：运行中也能先把表达式排好，停下后自动求值。</summary>
    public bool CanAddWatch => !string.IsNullOrWhiteSpace(WatchExpression);

    /// <summary>监视清单是否非空；空态提示用它切换可见性。</summary>
    public bool HasWatches => Watches.Count > 0;

    // ------------------------------------------------------------------ 监视窗口

    /// <summary>
    /// 提交监视表达式：去重后加入清单并立刻求值一次；运行中也可以先加（值停在「—」）。
    /// </summary>
    internal async Task AddWatchAsync()
    {
        var expression = WatchExpression.Trim();
        if (expression.Length == 0)
        {
            return;
        }

        if (!_watchExpressions.Contains(expression))
        {
            _watchExpressions.Add(expression);
            Watches.Add(new ArcDebugWatchItem(expression));
            RaisePropertyChanged(nameof(HasWatches));
        }

        WatchExpression = string.Empty;
        await RefreshWatchesAsync().ConfigureAwait(true);
    }

    private void RemoveWatch(ArcDebugWatchItem? item)
    {
        if (item is null)
        {
            return;
        }

        _watchExpressions.RemoveAll(expression =>
            string.Equals(expression, item.Expression, StringComparison.Ordinal));
        Watches.Remove(item);
        RaisePropertyChanged(nameof(HasWatches));
    }

    /// <summary>
    /// 按当前选中帧重新求值所有监视项。串行执行：DAP 单连接，并发 evaluate 只会在适配器侧排队并抢写锁。
    /// 版本号用于丢弃切帧 / 继续运行后才回来的过期结果。
    /// </summary>
    private async Task RefreshWatchesAsync()
    {
        var session = _session;
        if (session is null || !IsPaused || Watches.Count == 0)
        {
            ClearWatchValues();
            return;
        }

        var version = ++_watchVersion;
        var frameId = _selectedFrame?.Id;
        foreach (var item in Watches.ToArray())
        {
            if (version != _watchVersion)
            {
                return;
            }

            DebugEvaluation evaluation;
            try
            {
                evaluation = await session
                    .EvaluateAsync(item.Expression, frameId, CancellationToken.None)
                    .ConfigureAwait(true);
            }
            catch (DebugSessionException ex)
            {
                evaluation = new DebugEvaluation(item.Expression, ex.Message, null, IsError: true);
            }
            catch (InvalidOperationException ex)
            {
                // 会话在求值途中被停掉：当成一次失败求值，不打断面板。
                evaluation = new DebugEvaluation(item.Expression, ex.Message, null, IsError: true);
            }

            _post(() =>
            {
                if (version == _watchVersion)
                {
                    item.Apply(evaluation);
                }
            });
        }
    }

    /// <summary>把所有监视项退回占位符，并作废在途求值。</summary>
    private void ClearWatchValues()
    {
        _watchVersion++;
        foreach (var watch in Watches)
        {
            watch.Apply(null);
        }
    }
}
