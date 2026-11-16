namespace Lp.Abstractions.Debugging;

public enum DebugState
{
    Idle,
    Starting,
    Running,
    Paused,
    Terminated,
}

/// <summary>一次调试启动参数。DAP 适配器由 Lp.Debugger 解析，UI 只描述要调试的程序。</summary>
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

    public int TimeoutMs { get; init; } = 15000;
}

public sealed record BreakpointSpec(int Line, int? Column = null);

public sealed record DebugBreakpoint(int Line, int Column, bool Verified, string? Message);

public sealed record DebugStackFrame(int Id, string Name, string? FilePath, int Line, int Column);

public sealed record DebugScope(int VariablesReference, string Name, bool Expensive);

public sealed record DebugVariable(string Name, string Value, string? Type, int VariablesReference);

public sealed class DebugStateChangedEventArgs : EventArgs
{
    public DebugStateChangedEventArgs(DebugState state) => State = state;

    public DebugState State { get; }
}

public sealed class DebugStoppedEventArgs : EventArgs
{
    public DebugStoppedEventArgs(string reason, int threadId, bool allThreadsStopped)
    {
        Reason = reason;
        ThreadId = threadId;
        AllThreadsStopped = allThreadsStopped;
    }

    public string Reason { get; }

    public int ThreadId { get; }

    public bool AllThreadsStopped { get; }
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
