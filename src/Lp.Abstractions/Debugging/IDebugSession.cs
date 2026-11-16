namespace Lp.Abstractions.Debugging;

/// <summary>DAP 调试会话。GUI 只通过该接口驱动适配器，不依赖具体调试引擎。</summary>
public interface IDebugSession : IAsyncDisposable
{
    DebugState State { get; }

    /// <summary>当前停在断点/单步处的线程；未暂停时为 null。</summary>
    int? CurrentThreadId { get; }

    /// <summary>断点命中的最后一处源码行（1 基），用于编辑器执行行高亮。</summary>
    int? CurrentLine { get; }

    event EventHandler<DebugStateChangedEventArgs>? StateChanged;

    event EventHandler<DebugStoppedEventArgs>? Stopped;

    /// <summary>适配器异步改变了断点状态（例如模块加载后由未验证变为已验证）。</summary>
    event EventHandler<IReadOnlyList<DebugBreakpoint>>? BreakpointsChanged;

    event EventHandler<DebugOutputEventArgs>? Output;

    event EventHandler? Terminated;

    /// <summary>启动会话并下发初始断点，返回断点的验证状态（不含内部的入口断点）。</summary>
    Task<IReadOnlyList<DebugBreakpoint>> StartAsync(
        DebugLaunchOptions options,
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken);

    Task ContinueAsync(CancellationToken cancellationToken);

    Task PauseAsync(CancellationToken cancellationToken);

    Task StepOverAsync(CancellationToken cancellationToken);

    Task StepIntoAsync(CancellationToken cancellationToken);

    Task StepOutAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<DebugStackFrame>> GetStackFramesAsync(
        int? threadId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DebugScope>> GetScopesAsync(int frameId, CancellationToken cancellationToken);

    Task<IReadOnlyList<DebugVariable>> GetVariablesAsync(
        int variablesReference,
        CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}

public interface IDebugSessionFactory
{
    IDebugSession Create();
}
