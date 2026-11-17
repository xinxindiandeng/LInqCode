using System.Text.Json.Nodes;
using Lp.Abstractions.Debugging;

namespace Lp.Debugger.Dap;

/// <summary>基于 DAP 的调试会话：initialize → launch → 断点 → configurationDone，之后按事件驱动状态。</summary>
public sealed class DapDebugSession : IDebugSession
{
    private readonly Func<DebugLaunchOptions, IDebugAdapterTransport>? _transportFactory;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _stopLock = new(1, 1);
    private readonly object _gate = new();
    private TaskCompletionSource? _stopDrainSignal;
    private Task _entryRefresh = Task.CompletedTask;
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
    private int _entryLine;
    private int _entryArmed;

    public DapDebugSession(Func<DebugLaunchOptions, IDebugAdapterTransport>? transportFactory = null) =>
        _transportFactory = transportFactory;

    public DebugState State => (DebugState)Volatile.Read(ref _state);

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

    public async Task<IReadOnlyList<DebugBreakpoint>> StartAsync(
        DebugLaunchOptions options,
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(breakpoints);
        // 原子抢占 Idle→Starting：检查-置位之间留了窗口，并发双启会创建两套
        // transport/client，只有一套被字段持有，另一套的子进程直接泄漏。
        if (Interlocked.CompareExchange(ref _state, (int)DebugState.Starting, (int)DebugState.Idle)
            != (int)DebugState.Idle)
        {
            throw new InvalidOperationException("调试会话已经启动。");
        }

        StateChanged?.Invoke(this, new DebugStateChangedEventArgs(DebugState.Starting));
        try
        {
            _sourcePath = options.SourcePath;
            _transport = CreateTransport(options);
            var client = new DapClient(_transport.Input, _transport.Output);
            _client = client;
            client.EventReceived += OnEventAsync;
            client.Closed += OnClientClosed;
            client.Start();

            _initialized = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            await client.SendRequestAsync("initialize", BuildInitializeArguments(), cancellationToken)
                .ConfigureAwait(false);
            await _initialized.Task
                .WaitAsync(TimeSpan.FromMilliseconds(Math.Max(1000, options.TimeoutMs)), cancellationToken)
                .ConfigureAwait(false);

            await client.SendRequestAsync("launch", BuildLaunchArguments(options), cancellationToken)
                .ConfigureAwait(false);
            await client.SendRequestAsync(
                    "setExceptionBreakpoints",
                    new JsonObject { ["filters"] = new JsonArray() },
                    cancellationToken)
                .ConfigureAwait(false);

            _userBreakpoints = breakpoints;
            var verified = await SendBreakpointsAsync(
                    WithEntryBreakpoint(options.RunToLine, breakpoints),
                    breakpoints.Count,
                    cancellationToken)
                .ConfigureAwait(false);
            await client.SendRequestAsync("configurationDone", null, cancellationToken).ConfigureAwait(false);
            if (State != DebugState.Paused)
            {
                SetState(DebugState.Running);
            }

            return verified;
        }
        catch (Exception ex)
        {
            // 先抓 stderr 再 stop：适配器的致命原因通常只写在 stderr 里，
            // 只回一句 0x80004005 用户无从下手。
            var standardError = _transport?.StandardError.Trim() ?? string.Empty;
            await StopCoreAsync().ConfigureAwait(false);

            if (ex is OperationCanceledException)
            {
                throw;
            }

            if (ex is DebugSessionException sessionException)
            {
                if (string.IsNullOrEmpty(standardError))
                {
                    throw new DebugSessionException(
                        WithAdapterHint(sessionException.Message),
                        sessionException)
                    {
                        Code = sessionException.Code,
                    };
                }

                throw new DebugSessionException(
                    $"{WithAdapterHint(sessionException.Message)}{Environment.NewLine}适配器 stderr：{standardError}",
                    sessionException)
                {
                    Code = sessionException.Code,
                };
            }

            var detail = string.IsNullOrEmpty(standardError)
                ? ex.Message
                : $"{ex.Message}{Environment.NewLine}适配器 stderr：{standardError}";
            throw new DebugSessionException($"启动调试失败：{detail}", ex)
            {
                Code = DebugErrorCodes.InitializeFailed,
            };
        }
    }

    /// <summary>
    /// 适配器侧握手失败只剩十六进制号，补一句「下一步怎么办」。
    /// 只在真的是 E_FAIL 时追加，协议层错误保持原样，避免每条报错都挂一段长文。
    /// </summary>
    private static string WithAdapterHint(string message) =>
        message.Contains("0x80004005", StringComparison.OrdinalIgnoreCase)
            || message.Contains("E_FAIL", StringComparison.OrdinalIgnoreCase)
            ? $"{message}{Environment.NewLine}{DebugMessages.AdapterStartFailedHint}"
            : message;

    public Task<IReadOnlyList<DebugBreakpoint>> SetBreakpointsAsync(
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(breakpoints);
        _userBreakpoints = breakpoints;
        return SendBreakpointsAsync(breakpoints, breakpoints.Count, cancellationToken);
    }

    /// <summary>
    /// 启动时额外下发一个入口断点，让执行先停在用户代码第一行；
    /// 命中后由 <see cref="RemoveEntryBreakpointAsync"/> 撤掉，避免循环里重复命中。
    /// </summary>
    private IReadOnlyList<BreakpointSpec> WithEntryBreakpoint(int? runToLine, IReadOnlyList<BreakpointSpec> user)
    {
        if (runToLine is not { } line || line < 1 || user.Any(item => item.Line == line))
        {
            return user;
        }

        _entryLine = line;
        Interlocked.Exchange(ref _entryArmed, 1);
        return user.Append(new BreakpointSpec(line)).ToArray();
    }

    private async Task<IReadOnlyList<DebugBreakpoint>> SendBreakpointsAsync(
        IReadOnlyList<BreakpointSpec> breakpoints,
        int visibleCount,
        CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var specs = new JsonArray();
        foreach (var breakpoint in breakpoints)
        {
            var item = new JsonObject { ["line"] = breakpoint.Line };
            if (breakpoint.Column is { } column)
            {
                item["column"] = column;
            }

            specs.Add(item);
        }

        var arguments = new JsonObject
        {
            ["source"] = new JsonObject
            {
                ["name"] = Path.GetFileName(_sourcePath),
                ["path"] = _sourcePath,
            },
            ["breakpoints"] = specs,
            ["sourceModified"] = false,
        };
        var body = await client.SendRequestAsync("setBreakpoints", arguments, cancellationToken)
            .ConfigureAwait(false);

        var result = new List<DebugBreakpoint>();
        if (DapJson.Array(body, "breakpoints") is { } array)
        {
            var index = 0;
            foreach (var item in array)
            {
                var fallbackLine = index < breakpoints.Count ? breakpoints[index].Line : 0;
                result.Add(new DebugBreakpoint(
                    DapJson.Int(item, "line") ?? fallbackLine,
                    DapJson.Int(item, "column") ?? 1,
                    DapJson.Bool(item, "verified"),
                    DapJson.String(item, "message")));
                index++;
            }
        }

        if (result.Count == 0)
        {
            result.AddRange(breakpoints.Select(breakpoint =>
                new DebugBreakpoint(breakpoint.Line, breakpoint.Column ?? 1, false, null)));
        }

        // 入口断点追加在请求末尾且属于内部实现细节：只把用户断点对应的结果返回给 UI。
        // 按位置截断而不是按行号过滤，避免适配器把入口断点绑定到相邻行后泄漏到断点列表。
        var visible = result.Take(Math.Clamp(visibleCount, 0, result.Count)).ToArray();

        lock (_gate)
        {
            _breakpoints = visible;
        }

        return visible;
    }

    public Task ContinueAsync(CancellationToken cancellationToken) => ResumeAsync("continue", cancellationToken);

    public Task StepOverAsync(CancellationToken cancellationToken) => ResumeAsync("next", cancellationToken);

    public Task StepIntoAsync(CancellationToken cancellationToken) => ResumeAsync("stepIn", cancellationToken);

    public Task StepOutAsync(CancellationToken cancellationToken) => ResumeAsync("stepOut", cancellationToken);

    public async Task PauseAsync(CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var threadId = CurrentThreadId ?? await GetFirstThreadAsync(client, cancellationToken).ConfigureAwait(false);
        if (threadId is null)
        {
            return;
        }

        await client.SendRequestAsync(
                "pause",
                new JsonObject { ["threadId"] = threadId.Value },
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DebugStackFrame>> GetStackFramesAsync(
        int? threadId,
        CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var thread = threadId ?? CurrentThreadId ?? await GetFirstThreadAsync(client, cancellationToken).ConfigureAwait(false);
        if (thread is null)
        {
            return Array.Empty<DebugStackFrame>();
        }

        var body = await client.SendRequestAsync(
                "stackTrace",
                new JsonObject
                {
                    ["threadId"] = thread.Value,
                    ["startFrame"] = 0,
                    ["levels"] = 50,
                },
                cancellationToken)
            .ConfigureAwait(false);

        var frames = new List<DebugStackFrame>();
        if (DapJson.Array(body, "stackFrames") is not { } array)
        {
            return frames;
        }

        foreach (var item in array)
        {
            if (DapJson.Int(item, "id") is not { } id)
            {
                continue;
            }

            var source = item?["source"];
            frames.Add(new DebugStackFrame(
                id,
                DapJson.String(item, "name") ?? "?",
                DapJson.String(source, "path"),
                DapJson.Int(item, "line") ?? 0,
                DapJson.Int(item, "column") ?? 0));
        }

        return frames;
    }

    public async Task<IReadOnlyList<DebugScope>> GetScopesAsync(int frameId, CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var body = await client.SendRequestAsync(
                "scopes",
                new JsonObject { ["frameId"] = frameId },
                cancellationToken)
            .ConfigureAwait(false);

        var scopes = new List<DebugScope>();
        if (DapJson.Array(body, "scopes") is not { } array)
        {
            return scopes;
        }

        foreach (var item in array)
        {
            if (DapJson.Int(item, "variablesReference") is not { } reference)
            {
                continue;
            }

            scopes.Add(new DebugScope(
                reference,
                DapJson.String(item, "name") ?? "Scope",
                DapJson.Bool(item, "expensive")));
        }

        return scopes;
    }

    public async Task<IReadOnlyList<DebugVariable>> GetVariablesAsync(
        int variablesReference,
        CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var body = await client.SendRequestAsync(
                "variables",
                new JsonObject { ["variablesReference"] = variablesReference },
                cancellationToken)
            .ConfigureAwait(false);

        var variables = new List<DebugVariable>();
        if (DapJson.Array(body, "variables") is not { } array)
        {
            return variables;
        }

        foreach (var item in array)
        {
            var name = DapJson.String(item, "name");
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            variables.Add(new DebugVariable(
                name,
                DapJson.String(item, "value") ?? string.Empty,
                DapJson.String(item, "type"),
                DapJson.Int(item, "variablesReference") ?? 0));
        }

        return variables;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var client = _client;
        if (client is not null && State is not DebugState.Terminated)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                await client.SendRequestAsync(
                        "disconnect",
                        new JsonObject { ["terminateDebuggee"] = true },
                        timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (DebugSessionException)
            {
            }
        }

        await StopCoreAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        await StopCoreCoreAsync(force: true).ConfigureAwait(false);

        var stopSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _stopDrainSignal = stopSignal;
            if (Volatile.Read(ref _stopUsers) == 0)
            {
                stopSignal.TrySetResult();
            }
        }

        // 入口断点刷新是 fire-and-forget，它还会读 _cts.Token；必须等它退出再释放 CTS。
        var refreshDrained = await WaitQuietlyAsync(_entryRefresh).ConfigureAwait(false);
        var stopsDrained = await WaitQuietlyAsync(stopSignal.Task).ConfigureAwait(false);
        if (refreshDrained)
        {
            _cts.Dispose();
        }

        if (stopsDrained)
        {
            _stopLock.Dispose();
        }
    }

    private static async Task<bool> WaitQuietlyAsync(Task task)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            // 任务仍未结束：保留对应资源交给 GC，避免释放后仍被使用。
            return false;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private IDebugAdapterTransport CreateTransport(DebugLaunchOptions options)
    {
        if (_transportFactory is { } factory)
        {
            return factory(options);
        }

        // 用 ResolveRunnable 而不是 Resolve：netcoredbg 在含非 ASCII 字符的目录里
        // 会静默握手失败，这里顺手把适配器镜像到 ASCII 目录。
        var adapterPath = NetCoreDbgLocator.ResolveRunnable(options.AdapterPath)
            ?? throw new DebugSessionException(NetCoreDbgLocator.MissingAdapterMessage)
            {
                Code = DebugErrorCodes.AdapterNotFound,
            };
        return ProcessDebugAdapterTransport.Start(adapterPath, options.WorkingDirectory);
    }

    private static JsonObject BuildInitializeArguments() => new()
    {
        ["clientID"] = "lp",
        ["clientName"] = "Lp Query Workbench",
        ["adapterID"] = "coreclr",
        ["pathFormat"] = "path",
        ["linesStartAt1"] = true,
        ["columnsStartAt1"] = true,
        ["supportsVariableType"] = true,
        ["supportsVariablePaging"] = false,
        ["supportsRunInTerminalRequest"] = false,
        ["supportsMemoryReferences"] = false,
    };

    private static JsonObject BuildLaunchArguments(DebugLaunchOptions options)
    {
        var args = new JsonArray();
        foreach (var argument in options.ProgramArguments)
        {
            args.Add(argument);
        }

        return new JsonObject
        {
            ["program"] = options.ProgramPath,
            ["args"] = args,
            ["cwd"] = options.WorkingDirectory,
            ["stopAtEntry"] = false,
            ["justMyCode"] = false,
            // netcoredbg 的 VSCode 协议实现会**无条件**读取 env（vscodeprotocol.cpp 里直接
            // args["env"].get<...>()），缺键就抛 json out_of_range，launch 处理器整个异常退出：
            // 目标进程根本没被创建，configurationDone 只能等到 5 秒超时后回 0x80004005。
            // DAP 规范里 env 是可选的，所以这不是「严格校验」而是适配器的硬要求，必须显式给空对象。
            // netcoredbg 的 VSCode 协议用 arguments.at("env") 读环境变量：DAP 规范里 env 可选，
            // 缺键会抛 json out_of_range（被它内部 catch 成一行 LOGI 日志，不影响结果）。
            // 显式给空对象，让 trace 里不再出现这条噪声；不要顺手塞进本进程环境——
            // 适配器自己会合并父进程环境，多塞一份反而会把我们的变量泄进被调试查询。
            ["env"] = new JsonObject(),
        };
    }

    private async Task ResumeAsync(string command, CancellationToken cancellationToken)
    {
        var client = RequireClient();
        var thread = CurrentThreadId
            ?? await GetFirstThreadAsync(client, cancellationToken).ConfigureAwait(false);
        if (thread is null)
        {
            throw new DebugSessionException("当前没有可恢复的调试线程。") { Code = DebugErrorCodes.NotStarted };
        }

        var version = Volatile.Read(ref _stopVersion);
        await client.SendRequestAsync(
                command,
                new JsonObject { ["threadId"] = thread.Value },
                cancellationToken)
            .ConfigureAwait(false);

        // 适配器可能尚未发送 stopped/continued；只有期间没有新的停止事件才切回运行态。
        if (Volatile.Read(ref _stopVersion) == version)
        {
            SetCurrent(null, null);
            SetState(DebugState.Running);
        }
    }

    private async Task<int?> GetFirstThreadAsync(DapClient client, CancellationToken cancellationToken)
    {
        var body = await client.SendRequestAsync("threads", null, cancellationToken).ConfigureAwait(false);
        return DapJson.Array(body, "threads")?
            .Select(item => DapJson.Int(item, "id"))
            .FirstOrDefault(id => id is not null);
    }

    private Task OnEventAsync(string name, JsonNode? body)
    {
        switch (name)
        {
            case "initialized":
                _initialized?.TrySetResult(true);
                break;
            case "stopped":
                return HandleStoppedAsync(body);
            case "breakpoint":
                HandleBreakpointEvent(body);
                break;
            case "continued":
                Interlocked.Increment(ref _stopVersion);
                SetCurrent(null, null);
                SetState(DebugState.Running);
                break;
            case "output":
                var text = DapJson.String(body, "output");
                if (!string.IsNullOrEmpty(text))
                {
                    Output?.Invoke(this, new DebugOutputEventArgs(DapJson.String(body, "category") ?? "console", text));
                }

                break;
            case "terminated":
            case "exited":
                RaiseTerminated();
                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 适配器在模块加载或绑定失败后会异步推送 breakpoint 事件。
    /// ponytail: 仅按行号合并，不追踪 DAP 的 breakpoint.id；同一行不会出现两个断点，够用。
    /// </summary>
    private void HandleBreakpointEvent(JsonNode? body)
    {
        var node = body?["breakpoint"];
        if (DapJson.Int(node, "line") is not { } line || IsEntryOnlyLine(line))
        {
            return;
        }

        var reason = DapJson.String(body, "reason");
        var verified = DapJson.Bool(node, "verified");
        IReadOnlyList<DebugBreakpoint> snapshot;
        lock (_gate)
        {
            var list = _breakpoints.ToList();
            var index = list.FindIndex(item => item.Line == line);
            if (reason == "removed")
            {
                if (index >= 0)
                {
                    list.RemoveAt(index);
                }
            }
            else
            {
                var changed = new DebugBreakpoint(
                    line,
                    DapJson.Int(node, "column") ?? 1,
                    verified,
                    DapJson.String(node, "message"));
                if (index >= 0)
                {
                    list[index] = changed;
                }
                else
                {
                    list.Add(changed);
                }
            }

            _breakpoints = list;
            snapshot = list;
        }

        BreakpointsChanged?.Invoke(this, snapshot);
    }

    private async Task HandleStoppedAsync(JsonNode? body)
    {
        Interlocked.Increment(ref _stopVersion);
        var threadId = DapJson.Int(body, "threadId");
        var reason = DapJson.String(body, "reason") ?? "breakpoint";
        var allThreadsStopped = DapJson.Bool(body, "allThreadsStopped");
        SetCurrent(threadId, null);

        if (threadId is { } thread)
        {
            try
            {
                var frames = await GetStackFramesAsync(thread, _cts.Token).ConfigureAwait(false);
                DebugStackFrame? frame = null;
                foreach (var candidate in frames)
                {
                    if (IsSourceFrame(candidate))
                    {
                        frame = candidate;
                        break;
                    }
                }

                frame ??= frames.Count > 0 ? frames[0] : null;
                if (frame is { Line: > 0 })
                {
                    SetCurrent(thread, frame.Line);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (DebugSessionException)
            {
            }
        }

        SetState(DebugState.Paused);
        Stopped?.Invoke(this, new DebugStoppedEventArgs(reason, threadId ?? 0, allThreadsStopped));

        // 第一次停下即认为入口断点已完成使命，换成用户真实断点集合。
        if (Interlocked.Exchange(ref _entryArmed, 0) == 1)
        {
            // 链式跟踪：Dispose 要等这次刷新结束，不能让后一次覆盖前一次的任务句柄。
            _entryRefresh = RunAfterAsync(_entryRefresh, RemoveEntryBreakpointAsync());
        }
    }

    private static async Task RunAfterAsync(Task previous, Task current)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception)
        {
        }

        await current.ConfigureAwait(false);
    }

    private async Task RemoveEntryBreakpointAsync()
    {
        try
        {
            await SendBreakpointsAsync(_userBreakpoints, _userBreakpoints.Count, _cts.Token).ConfigureAwait(false);
        }
        catch (DebugSessionException)
        {
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>该行只对应内部入口断点（用户没有在同一行下断点）时才忽略适配器推送的断点事件。</summary>
    private bool IsEntryOnlyLine(int line) =>
        line == _entryLine && _userBreakpoints.All(breakpoint => breakpoint.Line != line);

    private bool IsSourceFrame(DebugStackFrame frame)
    {
        if (string.IsNullOrEmpty(frame.FilePath))
        {
            return false;
        }

        try
        {
            return string.Equals(
                Path.GetFullPath(frame.FilePath),
                Path.GetFullPath(_sourcePath),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private void OnClientClosed()
    {
        _transport?.Kill();
        RaiseTerminated();
    }

    private Task StopCoreAsync() => StopCoreCoreAsync(force: false);

    private async Task StopCoreCoreAsync(bool force)
    {
        Interlocked.Increment(ref _stopUsers);
        try
        {
            // 释放开始后新进的 Stop 不再触碰即将被释放的信号量；Dispose 自己的那一次用 force 放行。
            if (!force && Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            await _stopLock.WaitAsync().ConfigureAwait(false);
            try
            {
                // 先终止适配器进程：否则读循环会一直阻塞在管道上，DisposeAsync 永远等不到 EOF。
                var transport = _transport;
                _transport = null;
                transport?.Kill();

                if (_client is { } client)
                {
                    _client = null;
                    try
                    {
                        await client.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }

                if (transport is not null)
                {
                    await transport.DisposeAsync().ConfigureAwait(false);
                }

                RaiseTerminated();
            }
            finally
            {
                _stopLock.Release();
            }
        }
        finally
        {
            if (Interlocked.Decrement(ref _stopUsers) == 0)
            {
                TaskCompletionSource? signal;
                lock (_gate)
                {
                    signal = _stopDrainSignal;
                }

                signal?.TrySetResult();
            }
        }
    }

    private DapClient RequireClient() =>
        _client ?? throw new DebugSessionException("调试会话尚未启动。") { Code = DebugErrorCodes.NotStarted };

    private void SetCurrent(int? threadId, int? line)
    {
        lock (_gate)
        {
            _currentThreadId = threadId;
            _currentLine = line;
        }
    }

    private void SetState(DebugState state)
    {
        var previous = (DebugState)Interlocked.Exchange(ref _state, (int)state);
        if (previous != state)
        {
            StateChanged?.Invoke(this, new DebugStateChangedEventArgs(state));
        }
    }

    private void RaiseTerminated()
    {
        SetState(DebugState.Terminated);
        if (Interlocked.Exchange(ref _terminatedRaised, 1) == 0)
        {
            Terminated?.Invoke(this, EventArgs.Empty);
        }
    }
}
