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
    public async Task UpdateBreakpointsAsync(QueryTabViewModel tab)
    {
        var session = _session;
        if (session is null || !IsDebuggingTab(tab))
        {
            return;
        }

        try
        {
            var specs = tab.Breakpoints.Select(line => new BreakpointSpec(line)).ToArray();
            var verified = await session.SetBreakpointsAsync(specs, CancellationToken.None).ConfigureAwait(true);
            ApplyBreakpointResults(tab, verified);
        }
        catch (Exception ex) when (ex is DebugSessionException or ObjectDisposedException)
        {
            // 会话刚被停掉时下发必然失败：这是预期竞态，写进适配器输出即可。
            AppendOutput(ex.Message);
        }
    }

    /// <summary>断点在编辑器里被增删后调用：串行下发，避免快速连点时后发请求先落地。</summary>
    public void OnBreakpointsChanged(QueryTabViewModel tab)
    {
        if (!IsDebuggingTab(tab))
        {
            return;
        }

        _ = _breakpointUpdate = ChainBreakpointUpdateAsync(_breakpointUpdate, tab);
    }

    private async Task ChainBreakpointUpdateAsync(Task previous, QueryTabViewModel tab)
    {
        try
        {
            await previous.ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 上一轮下发已把失败写进适配器输出；链不能因此断掉，否则后续断点永远不落地。
        }

        await UpdateBreakpointsAsync(tab).ConfigureAwait(true);
    }

    private void RemoveBreakpoint(int line)
    {
        if (_tab is { } tab)
        {
            tab.Breakpoints.Remove(line);
        }
    }

    /// <summary>
    /// 「运行到光标（忽略断点）」置位：本次运行内把用户断点挂起，首次停下或会话结束即恢复。
    /// </summary>
    public bool RestoreBreakpointsAfterStop { get; set; }

    /// <summary>把临时挂起的断点放回启用集合；集合变更会触发一次下发，会话已结束则只是恢复界面状态。</summary>
    private void RestoreSuspendedBreakpoints(QueryTabViewModel? tab)
    {
        if (!RestoreBreakpointsAfterStop)
        {
            return;
        }

        RestoreBreakpointsAfterStop = false;
        (tab ?? _tab)?.EnableAllBreakpoints();
    }

    private void ApplyBreakpointResults(QueryTabViewModel tab, IReadOnlyList<DebugBreakpoint> breakpoints)
    {
        var items = new List<DebugBreakpointItem>(breakpoints.Count + tab.DisabledBreakpoints.Count);
        var verified = new List<int>(breakpoints.Count);
        // 禁用断点不会出现在适配器的返回里：面板要把它们补回来，用户才能看到「还在这儿，只是没启用」。
        foreach (var line in tab.DisabledBreakpoints)
        {
            items.Add(new DebugBreakpointItem(line, verified: false, message: null, enabled: false));
        }

        foreach (var breakpoint in breakpoints)
        {
            items.Add(new DebugBreakpointItem(breakpoint.Line, breakpoint.Verified, breakpoint.Message));
            if (breakpoint.Verified)
            {
                verified.Add(breakpoint.Line);
            }
        }

        items.Sort((left, right) => left.Line.CompareTo(right.Line));
        Breakpoints.ReplaceAll(items);
        tab.VerifiedBreakpoints.ReplaceAll(verified);
    }
}
