using System.Text;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

public sealed partial class ArcDebugController
{
    /// <summary>
    /// 「抛出异常时中断」（首次机会）。切换立刻生效：会话在跑就重下发过滤器，
    /// 没启动则只记在本地，由下一次启动带进启动参数。
    /// </summary>
    public bool BreakOnThrow
    {
        get => _breakOnThrow;
        set
        {
            if (SetProperty(ref _breakOnThrow, value))
            {
                _ = PushExceptionBreakpointsAsync();
            }
        }
    }

    /// <summary>「未经处理的异常时中断」。语义与生效时机同 <see cref="BreakOnThrow"/>。</summary>
    public bool BreakOnUnhandled
    {
        get => _breakOnUnhandled;
        set
        {
            if (SetProperty(ref _breakOnUnhandled, value))
            {
                _ = PushExceptionBreakpointsAsync();
            }
        }
    }

    /// <summary>当前勾选状态对应的过滤器集合，启动时覆盖到启动参数上。</summary>
    public DebugExceptionOptions ExceptionOptions => new(BreakOnThrow, BreakOnUnhandled);

    public async Task UpdateBreakpointsAsync(ArcDocument document)
    {
        var session = _session;
        if (session is null || !IsDebugging(document))
        {
            return;
        }

        try
        {
            var specs = document.Breakpoints.Select(line => new BreakpointSpec(line)).ToArray();
            var verified = await session.SetBreakpointsAsync(specs, CancellationToken.None).ConfigureAwait(true);
            ApplyBreakpointResults(document, verified);
        }
        catch (Exception ex) when (ex is DebugSessionException or ObjectDisposedException)
        {
            // 会话刚被停掉时下发必然失败：这是预期竞态，写进适配器输出即可。
            AppendOutput(ex.Message);
        }
    }

    /// <summary>断点在编辑器里被增删后调用：活动会话立即下发，未启动时只留在文档上。</summary>
    public void OnBreakpointsChanged(ArcDocument document)
    {
        if (!IsDebugging(document))
        {
            return;
        }

        // 快速连点断点会发出多次下发：并行时后到的可能先执行，调试器里的断点集合就停在旧状态。
        // 串到上一次后面即可——调用方在界面线程，赋值不需要锁。
        _ = _breakpointUpdate = ChainAsync(_breakpointUpdate, document);
    }

    private async Task ChainAsync(Task previous, ArcDocument document)
    {
        try
        {
            await previous.ConfigureAwait(true);
        }
        catch (Exception)
        {
            // 上一轮下发已把失败写进适配器输出；链不能因此断掉，否则后续断点永远不落地。
        }

        await UpdateBreakpointsAsync(document).ConfigureAwait(true);
    }

    /// <summary>
    /// 把当前开关状态推给在跑的会话。会话不存在时静默返回——此时勾选只影响下一次启动。
    /// </summary>
    private async Task PushExceptionBreakpointsAsync()
    {
        if (_session is { } session)
        {
            await session.SetExceptionBreakpointsAsync(ExceptionOptions, CancellationToken.None)
                .ConfigureAwait(true);
        }
    }

    /// <summary>
    /// 「运行到光标（忽略断点）」置位：本次运行内把用户断点挂起，首次停下或会话结束即恢复。
    /// </summary>
    public bool RestoreBreakpointsAfterStop { get; set; }

    /// <summary>把临时挂起的断点放回启用集合；集合变更会触发一次下发，会话已结束则只是恢复界面状态。</summary>
    private void RestoreSuspendedBreakpoints(ArcDocument? document)
    {
        if (!RestoreBreakpointsAfterStop)
        {
            return;
        }

        RestoreBreakpointsAfterStop = false;
        document?.EnableAllBreakpoints();
    }

    private void RemoveBreakpoint(int line) => _document?.RemoveBreakpoint(line);

    private void ApplyBreakpointResults(ArcDocument document, IReadOnlyList<DebugBreakpoint> breakpoints)
    {
        var items = new List<ArcBreakpointItem>(breakpoints.Count + document.DisabledBreakpoints.Count);
        var verified = new List<int>(breakpoints.Count);
        // 禁用断点不会出现在适配器的返回里：面板要把它们补回来，用户才能看到「还在这儿，只是没启用」。
        foreach (var line in document.DisabledBreakpoints)
        {
            items.Add(new ArcBreakpointItem(line, verified: false, message: null, enabled: false));
        }

        foreach (var breakpoint in breakpoints)
        {
            items.Add(new ArcBreakpointItem(breakpoint.Line, breakpoint.Verified, breakpoint.Message));
            if (breakpoint.Verified)
            {
                verified.Add(breakpoint.Line);
            }
        }

        items.Sort((left, right) => left.Line.CompareTo(right.Line));
        Breakpoints.ReplaceAll(items);
        document.VerifiedBreakpoints.ReplaceAll(verified);
    }

    private void OnBreakpointsChanged(object? sender, IReadOnlyList<DebugBreakpoint> breakpoints) =>
        _post(() =>
        {
            if (_document is { } document)
            {
                ApplyBreakpointResults(document, breakpoints);
            }
        });
}
