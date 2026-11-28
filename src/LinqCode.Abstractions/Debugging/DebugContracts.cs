namespace LinqCode.Abstractions.Debugging;

public enum DebugState
{
    Idle,
    Starting,
    Running,
    Paused,
    Terminated,
}

/// <summary>
/// 异常中断开关：对应 DAP <c>setExceptionBreakpoints</c> 的两个过滤器。
/// <para>
/// 【为什么是两条独立布尔】「首次机会」与「未处理」是两道不同的闸：前者在异常刚被抛出、
/// 还没被任何 catch 接住时就停，后者只在异常真正逃出被调试代码时才停。两者可以同时打开——
/// 先停在抛出点看现场，继续执行后再停在逃逸点看是谁没接住。
/// </para>
/// <para>
/// 【为什么默认全关】保持「只在自己下的断点上停」这一既有行为不变；需要时由用户在
/// 「调试」菜单里显式打开，不做隐式打扰。
/// </para>
/// </summary>
public sealed record DebugExceptionOptions(bool BreakOnThrow = false, bool BreakOnUnhandled = false)
{
    /// <summary>两条都关：下发的过滤器列表为空，等于适配器的默认行为（不因异常停下）。</summary>
    public static DebugExceptionOptions None { get; } = new();

    /// <summary>两条都关，无需向适配器下发任何过滤器。</summary>
    public bool IsEmpty => !BreakOnThrow && !BreakOnUnhandled;
}

/// <summary>
/// DAP <c>stopped</c> 事件的 <c>reason</c> 取值。
/// <para>
/// 【为什么集中定义】两个前端都要判断「这次是不是异常停下」来决定状态栏文案。字符串写错
/// 不会编译失败，只会静默少一次提示，因此收在一处便于对照 DAP 规范核对。
/// </para>
/// </summary>
public static class DebugStopReasons
{
    public const string Step = "step";

    public const string Breakpoint = "breakpoint";

    public const string Exception = "exception";

    public const string Pause = "pause";

    public const string Entry = "entry";

    /// <summary>
    /// 指令指针被 <c>goto</c> 移动后停下。DAP 规范里 <c>goto</c> 是「恢复线程并停在目标位置」，
    /// 适配器随后照常发 <c>stopped</c>，因此两端不需要为它单独写刷新逻辑。
    /// </summary>
    public const string Goto = "goto";
}

/// <summary>一次调试启动参数。DAP 适配器由 LinqCode.Debugger 解析，UI 只描述要调试的程序。</summary>
public sealed record DebugLaunchOptions
{
    public required string ProgramPath { get; init; }

    public IReadOnlyList<string> ProgramArguments { get; init; } = Array.Empty<string>();

    public string WorkingDirectory { get; init; } = Environment.CurrentDirectory;

    /// <summary>断点与调用栈使用的源码路径，必须与编译时 #line 目标一致。</summary>
    public string SourcePath { get; init; } = "query.linq";

    public string? AdapterPath { get; init; }

    /// <summary>启动后先停在该源码行（1 基），用于"调试从第一行代码开始"；命中后自动移除。</summary>
    public int? RunToLine { get; init; }

    /// <summary>
    /// 启动时下发的异常断点开关。界面用它覆盖「调试」菜单里的当前勾选状态，
    /// 默认<see cref="DebugExceptionOptions.None"/>（不下发任何过滤器，行为与未支持该功能时一致）。
    /// </summary>
    public DebugExceptionOptions ExceptionBreakpoints { get; init; } = DebugExceptionOptions.None;

    public int TimeoutMs { get; init; } = 15000;
}

/// <summary>
/// 调试适配器声明支持的可选能力，来自 DAP <c>initialize</c> 响应的 capabilities 字段。
/// <para>
/// 【为什么要有这一层】DAP 的可选请求不是「发过去就行」：适配器可能根本没有实现它。
/// netcoredbg 对 <c>gotoTargets</c> / <c>goto</c> / <c>setNextStatement</c> 一律回
/// <c>success=false</c> + <c>0x80004001</c>（E_NOTIMPL）——不会崩，也不会在协议层报错，
/// 只是「点了没反应」。界面必须在动手之前就知道能不能做，才能把菜单项正确地置灰，
/// 而不是等用户点了才在输出区里看到一行英文字节码。
/// </para>
/// <para>
/// 【为什么不缓存假值】能力只由适配器自己的响应填充；拿不到响应就是「不支持」，
/// 不做「先假定支持、失败再回退」——那会让同一个菜单项在不同适配器上时灰时亮且无规律可循。
/// </para>
/// </summary>
public sealed record DebugSessionCapabilities
{
    /// <summary>会话未启动、或适配器没有声明任何可选能力时的取值。</summary>
    public static DebugSessionCapabilities None { get; } = new();

    /// <summary>
    /// 是否支持「设置下一语句」：需要 <c>gotoTargets</c>（列出行内可跳转目标）与
    /// <c>goto</c>（真正移动指令指针）两个请求。
    /// <para>取值直接对应 initialize 响应里的 <c>supportsGotoTargetsRequest</c>。</para>
    /// </summary>
    public bool SupportsSetNextStatement { get; init; }
}

/// <summary>
/// 「设置下一语句」的结果。
/// <para>
/// 【为什么失败也走返回值】不支持该功能的适配器是常态（netcoredbg 就是），
/// 这不该表现为异常：异常会经两端的 <c>RunGuardedAsync</c> 变成红字输出，
/// 让用户以为调试会话坏了。返回 <see cref="Moved"/> = false 时，
/// <see cref="Reason"/> 是可以直接显示的人话，界面按普通提示处理即可。
/// </para>
/// </summary>
public sealed record DebugSetNextStatementResult(bool Moved, string? Reason = null)
{
    /// <summary>指令指针已移到目标行。</summary>
    public static DebugSetNextStatementResult Success { get; } = new(true);

    /// <summary>适配器不支持，或目标行无法跳转；<paramref name="reason"/> 为可展示原因。</summary>
    public static DebugSetNextStatementResult Unsupported(string reason) => new(false, reason);
}

public sealed record BreakpointSpec(int Line, int? Column = null);

public sealed record DebugBreakpoint(int Line, int Column, bool Verified, string? Message);

public sealed record DebugStackFrame(int Id, string Name, string? FilePath, int Line, int Column);

public sealed record DebugScope(int VariablesReference, string Name, bool Expensive);

public sealed record DebugVariable(string Name, string Value, string? Type, int VariablesReference);

/// <summary>
/// 「监视」里一个表达式的求值结果。
/// <para>
/// 【为什么错误也走返回值】求值失败是常态：用户可能输入半截表达式、变量还没进入作用域、
/// 或者停在别的帧上。这些都不该让调试会话抛异常（那会把整个暂停状态搞坏），
/// 所以适配器返回的失败消息折叠成 <see cref="IsError"/> = true 的结果，界面直接当文本显示。
/// </para>
/// <para>【VariablesReference】非 0 表示结果还有子成员（如展开对象、数组），可继续用 variables 请求拉取。</para>
/// </summary>
public sealed record DebugEvaluation(
    string Expression,
    string Value,
    string? Type,
    bool IsError,
    int VariablesReference = 0);

public sealed class DebugStateChangedEventArgs : EventArgs
{
    public DebugStateChangedEventArgs(DebugState state) => State = state;

    public DebugState State { get; }
}

public sealed class DebugStoppedEventArgs : EventArgs
{
    public DebugStoppedEventArgs(string reason, int threadId, bool allThreadsStopped, string? description = null)
    {
        Reason = reason;
        ThreadId = threadId;
        AllThreadsStopped = allThreadsStopped;
        Description = description;
    }

    /// <summary>停下原因，取值见 <see cref="DebugStopReasons"/>。</summary>
    public string Reason { get; }

    public int ThreadId { get; }

    public bool AllThreadsStopped { get; }

    /// <summary>
    /// 停下原因的补充说明。异常停下时形如
    /// <c>System.DivideByZeroException: Attempted to divide by zero.</c>；
    /// 普通断点通常为 null（适配器只在有话说时才填 <c>stopped.text</c>）。
    /// </summary>
    public string? Description { get; }

    /// <summary>本次停下是否由异常触发（决定状态栏是否提示「已暂停（异常）」）。</summary>
    public bool IsException => string.Equals(Reason, DebugStopReasons.Exception, StringComparison.Ordinal);
}

public sealed class DebugOutputEventArgs : EventArgs
{
    public DebugOutputEventArgs(string category, string text)
    {
        Category = category;
        Text = text;
    }

    public string Category { get; }

    public string Text { get; }
}

/// <summary>带可操作错误码的调试失败；消息可直接展示给用户。</summary>
public sealed class DebugSessionException : Exception
{
    public DebugSessionException()
    {
    }

    public DebugSessionException(string message)
        : base(message)
    {
    }

    public DebugSessionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public string? Code { get; init; }
}

public static class DebugErrorCodes
{
    public const string AdapterNotFound = "DBG.ADAPTER_NOT_FOUND";
    public const string AdapterStartFailed = "DBG.ADAPTER_START_FAILED";
    public const string InitializeFailed = "DBG.INITIALIZE_FAILED";
    public const string NotStarted = "DBG.NOT_STARTED";
    public const string Protocol = "DBG.PROTOCOL";
}
