using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

/// <summary>基于 DAP 的调试会话：initialize → launch → 断点 → configurationDone，之后按事件驱动状态。</summary>
public sealed partial class DapDebugSession : IDebugSession
{
    private readonly Func<DebugLaunchOptions, IDebugAdapterTransport>? _transportFactory;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _stopLock = new(1, 1);
    private readonly object _gate = new();
    private TaskCompletionSource? _stopDrainSignal;
    /// <summary>临时断点的下发/撤销链：所有 setBreakpoints 变更都串在这条链上，避免互相覆盖。</summary>
    private Task _transientRefresh = Task.CompletedTask;
    private int _stopUsers;

    private IDebugAdapterTransport? _transport;
    private DapClient? _client;
    private TaskCompletionSource<bool>? _initialized;
    private int _state;
    private int _stopVersion;
    private int _terminatedRaised;
    private int _disposed;
    private int? _currentThreadId;
    private int? _currentLine;
    private string _sourcePath = "query.linq";
    private IReadOnlyList<DebugBreakpoint> _breakpoints = Array.Empty<DebugBreakpoint>();
    private IReadOnlyList<BreakpointSpec> _userBreakpoints = Array.Empty<BreakpointSpec>();
    private int _transientLine;
    private int _transientArmed;
    /// <summary>initialize 响应里声明的能力；未启动时保持 None，界面据此决定入口是否可点。</summary>
    private DebugSessionCapabilities _capabilities = DebugSessionCapabilities.None;

    public DapDebugSession(Func<DebugLaunchOptions, IDebugAdapterTransport>? transportFactory = null) =>
        _transportFactory = transportFactory;

    public DebugState State => (DebugState)Volatile.Read(ref _state);

    public DebugSessionCapabilities Capabilities => Volatile.Read(ref _capabilities);

    public int? CurrentThreadId
    {
        get
        {
            lock (_gate)
            {
                return _currentThreadId;
            }
        }
    }

    public int? CurrentLine
    {
        get
        {
            lock (_gate)
            {
                return _currentLine;
            }
        }
    }

    public event EventHandler<DebugStateChangedEventArgs>? StateChanged;

    public event EventHandler<DebugStoppedEventArgs>? Stopped;

    public event EventHandler<IReadOnlyList<DebugBreakpoint>>? BreakpointsChanged;

    public event EventHandler<DebugOutputEventArgs>? Output;

    public event EventHandler? Terminated;
}
