namespace LinqCode.Abstractions.Debugging;

/// <summary>DAP 调试会话。GUI 只通过该接口驱动适配器，不依赖具体调试引擎。</summary>
public interface IDebugSession : IAsyncDisposable
{
    DebugState State { get; }

    /// <summary>当前停在断点/单步处的线程；未暂停时为 null。</summary>
    int? CurrentThreadId { get; }

    /// <summary>
    /// 适配器在 <c>initialize</c> 里声明的可选能力。会话未启动时为
    /// <see cref="DebugSessionCapabilities.None"/>（不是 null：界面不必写空判断）。
    /// </summary>
    DebugSessionCapabilities Capabilities { get; }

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

    /// <summary>
    /// 运行期改变异常中断开关。
    /// <para>
    /// 启动时的那一份走 <see cref="DebugLaunchOptions.ExceptionBreakpoints"/>（必须早于
    /// <c>configurationDone</c> 下发才生效）；本方法供暂停中临时加开/关掉使用，
    /// 适配器侧会立即重算异常断点集合。
    /// </para>
    /// </summary>
    Task SetExceptionBreakpointsAsync(DebugExceptionOptions options, CancellationToken cancellationToken);

    Task ContinueAsync(CancellationToken cancellationToken);

    Task PauseAsync(CancellationToken cancellationToken);

    Task StepOverAsync(CancellationToken cancellationToken);

    Task StepIntoAsync(CancellationToken cancellationToken);

    Task StepOutAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 继续执行直到停在指定源码行（1 基），用于「运行到光标」。
    /// <para>
    /// 适配器侧没有 DAP <c>goto</c>（netcoredbg 只实现 continue/pause/stepIn/stepOut/next），
    /// 因此实现方要用「临时断点 + continue」模拟：命中后自动撤销，
    /// 这个临时断点不能出现在 <see cref="SetBreakpointsAsync"/> 维护的用户断点集合里。
    /// </para>
    /// </summary>
    Task RunToLineAsync(int line, CancellationToken cancellationToken);

    /// <summary>
    /// 设置下一语句：把指令指针移到指定源码行（1 基），**不执行**中间代码。
    /// <para>
    /// 【与 <see cref="RunToLineAsync"/> 的区别】运行到光标是「跑过去」（中间代码会执行、副作用会发生），
    /// 本方法是「跳过去」（指令指针直接改写）。两者只在目标行位于当前位置之后时才看起来相似，
    /// 因此绝不能互相顶替。
    /// </para>
    /// <para>
    /// 【不支持不抛异常】适配器没有该能力时返回
    /// <see cref="DebugSetNextStatementResult.Moved"/> = false 并附原因，
    /// 界面按普通提示显示。调用方应先用 <see cref="Capabilities"/> 判断并置灰入口。
    /// </para>
    /// </summary>
    Task<DebugSetNextStatementResult> SetNextStatementAsync(int line, CancellationToken cancellationToken);

    Task<IReadOnlyList<DebugStackFrame>> GetStackFramesAsync(
        int? threadId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DebugScope>> GetScopesAsync(int frameId, CancellationToken cancellationToken);

    Task<IReadOnlyList<DebugVariable>> GetVariablesAsync(
        int variablesReference,
        CancellationToken cancellationToken);

    /// <summary>
    /// 在当前暂停点求值一个表达式（「监视」窗口用）。
    /// </summary>
    /// <param name="expression">用户输入的任意 C# 表达式，如 <c>order.Total * 1.1</c>。</param>
    /// <param name="frameId">求值所用的栈帧；为 null 时由适配器选当前帧。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>
    /// 求值结果。<paramref name="expression"/> 非法或不在作用域时**不抛异常**，
    /// 而是返回 <see cref="DebugEvaluation.IsError"/> = true 且 <c>Value</c> 为适配器给的原因。
    /// </returns>
    Task<DebugEvaluation> EvaluateAsync(
        string expression,
        int? frameId,
        CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}

public interface IDebugSessionFactory
{
    IDebugSession Create();
}
