using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Localization;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Shell;

namespace LinqCode.UI.Debugging;

public sealed partial class DebuggerViewModel
{
    /// <summary>监视输入框的内容；回车（或点 +）时提交。</summary>
    public string WatchExpression
    {
        get => _watchExpression;
        set
        {
            if (SetProperty(ref _watchExpression, value))
            {
                OnPropertyChanged(nameof(CanAddWatch));
                (AddWatchCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>只要求「有内容」——暂停与否交给 CanExecute 之外的路径判断，
    /// 这样用户可以在运行中先把表达式排好，停下后自动求值。</summary>
    public bool CanAddWatch => !string.IsNullOrWhiteSpace(WatchExpression);

    // ------------------------------------------------------------------ 监视窗口

    /// <summary>
    /// 提交监视表达式：去重后加入清单，并在当前暂停帧立刻求值一次。
    /// 运行中也可以先加（值停在「—」），下次停下会自动补算。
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
            Watches.Add(new DebugWatchItem(expression));
        }

        WatchExpression = string.Empty;
        await RefreshWatchesAsync().ConfigureAwait(true);
    }

    private void RemoveWatch(DebugWatchItem? item)
    {
        if (item is null)
        {
            return;
        }

        _watchExpressions.RemoveAll(expression =>
            string.Equals(expression, item.Expression, StringComparison.Ordinal));
        Watches.Remove(item);
    }

    /// <summary>
    /// 按当前选中帧重新求值所有监视项。
    /// <para>
    /// 【为什么串行】DAP 只有一条连接，并发 <c>evaluate</c> 只会在适配器侧排队，
    /// 还会和断点下发抢写锁；监视项通常只有个位数，串行反而更稳。
    /// </para>
    /// <para>
    /// 【为什么带版本号】切帧或继续运行时上一次的求值还可能在途，
    /// 回来时若已换了帧就必须丢弃，否则会把旧帧的值写到新帧的界面上。
    /// </para>
    /// </summary>
    private async Task RefreshWatchesAsync()
    {
        var session = _session;
        // 没有会话、不在暂停点、清单为空时，一律退回占位符（不能留着上次的值假装还有效）。
        if (session is null || !IsPaused || Watches.Count == 0)
        {
            ClearWatchValues();
            return;
        }

        var version = ++_watchVersion;
        var frameId = SelectedFrame?.Id;
        foreach (var item in Watches.ToArray())
        {
            if (version != _watchVersion)
            {
                return;
            }

            try
            {
                var evaluation = await session
                    .EvaluateAsync(item.Expression, frameId, CancellationToken.None)
                    .ConfigureAwait(true);
                item.Apply(evaluation);
            }
            catch (DebugSessionException ex)
            {
                item.Apply(new DebugEvaluation(item.Expression, ex.Message, null, IsError: true));
            }
            catch (InvalidOperationException ex)
            {
                // 会话在求值途中被停掉：当作一次失败的求值，不打断面板。
                item.Apply(new DebugEvaluation(item.Expression, ex.Message, null, IsError: true));
            }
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
