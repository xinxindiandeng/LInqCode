using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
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
            var initializeBody = await client
                .SendRequestAsync("initialize", BuildInitializeArguments(), cancellationToken)
                .ConfigureAwait(false);
            // 能力必须在 launch 之前落定：界面在这之后就可能问「能不能设置下一语句」，
            // 晚一步填就会让先到的菜单项永远灰着。
            Volatile.Write(ref _capabilities, ParseCapabilities(initializeBody));
            await _initialized.Task
                .WaitAsync(TimeSpan.FromMilliseconds(Math.Max(1000, options.TimeoutMs)), cancellationToken)
                .ConfigureAwait(false);

            await client.SendRequestAsync("launch", BuildLaunchArguments(options), cancellationToken)
                .ConfigureAwait(false);
            await SendExceptionBreakpointsAsync(options.ExceptionBreakpoints, cancellationToken)
                .ConfigureAwait(false);

            _userBreakpoints = breakpoints;
            var verified = await SendBreakpointsAsync(
                    WithTransientBreakpoint(options.RunToLine, breakpoints),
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
        ["clientName"] = "LinqCode",
        ["adapterID"] = "coreclr",
        ["pathFormat"] = "path",
        ["linesStartAt1"] = true,
        ["columnsStartAt1"] = true,
        ["supportsVariableType"] = true,
        ["supportsVariablePaging"] = false,
        ["supportsRunInTerminalRequest"] = false,
        ["supportsMemoryReferences"] = false,
    };

    /// <summary>
    /// 从 <c>initialize</c> 响应里读出可选能力。
    /// <para>
    /// 【只认适配器自己声明的字段】<c>supportsGotoTargetsRequest</c> 缺省即「不支持」。
    /// netcoredbg 的真实响应里没有这个字段（实测：只有 exceptionBreakpointFilters、
    /// supportsSetVariable、supportsSetExpression 等十来项），所以「设置下一语句」在它上面恒为不可用。
    /// </para>
    /// </summary>
    private static DebugSessionCapabilities ParseCapabilities(JsonNode? initializeBody) =>
        new() { SupportsSetNextStatement = DapJson.Bool(initializeBody, "supportsGotoTargetsRequest") };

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
}
