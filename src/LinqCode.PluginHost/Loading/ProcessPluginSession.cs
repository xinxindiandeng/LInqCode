using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Protocol;
using LinqCode.Protocol.Plugins;
using LinqCode.Protocol.Rpc;
using Microsoft.Extensions.Logging;
using StreamJsonRpc;

namespace LinqCode.PluginHost.Loading;

internal sealed class ProcessPluginOptions
{
    /// <summary>允许启动的可执行文件；为空时拒绝启动，避免进程插件成为任意命令入口。</summary>
    public IReadOnlyCollection<string> AllowedExecutables { get; init; } = Array.Empty<string>();

    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan CancelGrace { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(3);
}

/// <summary>
/// 进程插件命令代理：命名管道握手、命令转发、超时取消与崩溃隔离。
/// 仅覆盖命令贡献；驱动/渲染器仍要求进程内插件。
/// </summary>
internal sealed class ProcessPluginSession : IAsyncDisposable
{
    private readonly ProcessPluginOptions _options;
    private readonly IErrorReporter? _reporter;
    private readonly ILogger? _logger;
    private readonly string _hostVersion;
    private Process? _process;
    private NamedPipeServerStream? _server;
    private JsonRpc? _rpc;
    private IPluginRpc? _proxy;
    private Task<string>? _stderr;
    private Task<string>? _stdout;
    private string? _pluginId;
    private int? _exitCode;

    public ProcessPluginSession(
        ProcessPluginOptions options,
        IErrorReporter? reporter = null,
        ILogger? logger = null,
        string hostVersion = "0.1.0")
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _reporter = reporter;
        _logger = logger;
        _hostVersion = hostVersion;
    }

    public string? PluginId => _pluginId;

    public bool IsAlive =>
        _process is { HasExited: false } &&
        _rpc is { IsDisposed: false };

    public int? ExitCode
    {
        get
        {
            try
            {
                if (_process is { HasExited: true })
                {
                    _exitCode = _process.ExitCode;
                }
            }
            catch (InvalidOperationException)
            {
            }

            return _exitCode;
        }
    }

    public async Task<PluginHelloResponse> StartAsync(
        string executablePath,
        string expectedPluginId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(executablePath);
        ArgumentException.ThrowIfNullOrEmpty(expectedPluginId);
        if (!IsAllowed(executablePath))
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessStart,
                $"进程插件可执行文件不在白名单：{executablePath}");
        }

        if (!File.Exists(executablePath))
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessStart,
                $"找不到进程插件可执行文件：{executablePath}");
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        // 名字必须短：Unix 上它会落成 $TMPDIR/CoreFxPipe_<name> 的 socket 文件，
        // 而 sun_path 只容 104 字节。macOS 的 TMPDIR（/var/folders/xx/xxxxxxxx/T/）比
        // Linux 的 /tmp 长约 40 字符，原本 32 字符的 GUID 正好把总长顶到 105 —— Linux 绿、
        // macOS 全红。8 字节随机（16 hex）对「同机并发的几个插件会话」已经够用。
        var pipeName = ProtocolConstants.PipePrefix + "plugin-"
            + Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        _server = PluginRpcConnection.CreateServerStream(pipeName);

        try
        {
            _process = StartProcess(executablePath, pipeName, token);
            _pluginId = expectedPluginId;
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            handshake.CancelAfter(_options.HandshakeTimeout);

            await _server.WaitForConnectionAsync(handshake.Token).ConfigureAwait(false);

            _rpc = RpcConnection.CreateRpc(_server);
            _proxy = _rpc.Attach<IPluginRpc>();
            _rpc.StartListening();

            var hello = await _proxy
                .HelloAsync(
                    new PluginHelloRequest(token, _hostVersion, PluginRpcConstants.CurrentApiVersion),
                    handshake.Token)
                .ConfigureAwait(false);

            ValidateHello(hello, expectedPluginId);
            _pluginId = hello.PluginId;
            _logger?.LogInformation(
                "进程插件已连接：{PluginId} Pid={Pid}",
                _pluginId,
                _process.Id);
            return hello;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            var exception = new PluginLoadException(
                PluginErrorCodes.ProcessHandshake,
                $"进程插件握手超时：{expectedPluginId}");
            Report(exception, "Handshake");
            await DisposeAsync().ConfigureAwait(false);
            throw exception;
        }
        catch (OperationCanceledException)
        {
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var failure = exception as PluginLoadException ??
                          new PluginLoadException(
                              PluginErrorCodes.ProcessHandshake,
                              $"进程插件握手失败：{exception.Message}",
                              exception);
            Report(failure, "Handshake");
            await DisposeAsync().ConfigureAwait(false);
            throw failure;
        }
    }

    public async Task<PluginCommandResponse> ExecuteCommandAsync(
        PluginCommandRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var proxy = _proxy ?? throw new InvalidOperationException("进程插件尚未启动。");

        var call = proxy.ExecuteCommandAsync(request, CancellationToken.None);
        using var timeoutTimer = new CancellationTokenSource();
        var timeout = Task.Delay(_options.CommandTimeout, timeoutTimer.Token);
        var cancellation = Task.Delay(Timeout.Infinite, cancellationToken);
        var completed = await Task
            .WhenAny(call, timeout, cancellation)
            .ConfigureAwait(false);
        timeoutTimer.Cancel();

        if (ReferenceEquals(completed, call))
        {
            try
            {
                return await call.ConfigureAwait(false);
            }
            catch (Exception exception) when (IsCrashed(exception))
            {
                throw await CreateCrashExceptionAsync(request.CommandId, exception).ConfigureAwait(false);
            }
        }

        Observe(call);
        await TryCancelAsync(request.CommandId).ConfigureAwait(false);
        if (ReferenceEquals(completed, cancellation))
        {
            cancellationToken.ThrowIfCancellationRequested();
        }

        var timeoutException = new PluginLoadException(
            PluginErrorCodes.ProcessTimeout,
            $"进程插件命令超时：{request.CommandId}");
        Report(timeoutException, request.CommandId);
        throw timeoutException;
    }

    public async ValueTask DisposeAsync()
    {
        var rpc = _rpc;
        _rpc = null;
        _proxy = null;

        if (rpc is not null)
        {
            try
            {
                rpc.Dispose();
            }
            catch (Exception exception)
            {
                _logger?.LogDebug(exception, "进程插件 RPC 释放异常：{PluginId}", _pluginId);
            }
        }

        if (_server is not null)
        {
            try
            {
                await _server.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logger?.LogDebug(exception, "进程插件管道服务释放异常：{PluginId}", _pluginId);
            }

            _server = null;
        }

        await StopProcessAsync().ConfigureAwait(false);
    }

    private Process StartProcess(string executablePath, string pipeName, string token)
    {
        var info = new ProcessStartInfo(executablePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(executablePath) ?? AppContext.BaseDirectory,
        };
        info.ArgumentList.Add(PluginRpcConstants.PipeArgument);
        info.ArgumentList.Add(pipeName);
        info.ArgumentList.Add(PluginRpcConstants.TokenArgument);
        info.ArgumentList.Add(token);

        Process process;
        try
        {
            process = Process.Start(info) ??
                      throw new PluginLoadException(
                          PluginErrorCodes.ProcessStart,
                          $"进程插件启动失败：{executablePath}");
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessStart,
                $"进程插件启动失败：{exception.Message}",
                exception);
        }

        _stderr = process.StandardError.ReadToEndAsync();
        _stdout = process.StandardOutput.ReadToEndAsync();
        return process;
    }

    private void ValidateHello(PluginHelloResponse hello, string expectedPluginId)
    {
        if (!string.Equals(hello.PluginId, expectedPluginId, StringComparison.Ordinal))
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessProtocol,
                $"进程插件身份不匹配：期望 {expectedPluginId}，实际 {hello.PluginId}");
        }

        if (!IsCompatibleApiVersion(hello.ApiVersion))
        {
            throw new PluginLoadException(
                PluginErrorCodes.ProcessProtocol,
                $"进程插件 RPC 版本不兼容：{hello.ApiVersion}");
        }
    }

    private static bool IsCompatibleApiVersion(string apiVersion) =>
        Version.TryParse(apiVersion, out var actual) &&
        Version.TryParse(PluginRpcConstants.CurrentApiVersion, out var expected) &&
        actual.Major == expected.Major;

    private bool IsCrashed(Exception exception) =>
        exception is ConnectionLostException or IOException or ObjectDisposedException ||
        _process is { HasExited: true };

    private async Task<PluginLoadException> CreateCrashExceptionAsync(
        string commandId,
        Exception cause)
    {
        var stderr = await ReadStderrAsync().ConfigureAwait(false);
        var exitCode = await StopProcessAsync().ConfigureAwait(false);
        var exception = new PluginLoadException(
            PluginErrorCodes.ProcessCrashed,
            $"进程插件执行命令 {commandId} 时退出（exit={exitCode?.ToString() ?? "unavailable"}）",
            cause);
        Report(exception, commandId, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["exitCode"] = exitCode?.ToString() ?? string.Empty,
            ["stderr"] = stderr,
        });
        return exception;
    }

    private static void Observe(Task task) =>
        _ = task.ContinueWith(
            completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private async Task TryCancelAsync(string commandId)
    {        var proxy = _proxy;
        if (proxy is null)
        {
            return;
        }

        using var grace = new CancellationTokenSource(_options.CancelGrace);
        try
        {
            await proxy
                .CancelAsync(new PluginCancelRequest(commandId), grace.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.LogDebug(exception, "进程插件取消失败：{CommandId}", commandId);
        }
    }

    private async Task<int?> StopProcessAsync()
    {
        var process = _process;
        if (process is null)
        {
            return null;
        }

        int? exitCode = null;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            using var timeout = new CancellationTokenSource(_options.ShutdownTimeout);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            exitCode = process.ExitCode;
            _exitCode = exitCode;
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or Win32Exception
            or OperationCanceledException)
        {
            _logger?.LogDebug(exception, "进程插件停止异常：{PluginId}", _pluginId);
        }
        finally
        {
            // 进程已退出，排空 stdout/stderr 读取任务并观察其异常，避免未观察的 TaskException。
            await ObserveDrainAsync(_stdout, "stdout").ConfigureAwait(false);
            await ObserveDrainAsync(_stderr, "stderr").ConfigureAwait(false);
            _stdout = null;
            _stderr = null;

            process.Dispose();
            _process = null;
        }

        return exitCode;
    }

    private async Task ObserveDrainAsync(Task<string>? drain, string name)
    {
        if (drain is null)
        {
            return;
        }

        try
        {
            await drain.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.LogDebug(exception, "进程插件 {Stream} 排空异常：{PluginId}", name, _pluginId);
        }
    }

    private async Task<string> ReadStderrAsync()
    {
        var stderr = _stderr;
        if (stderr is null)
        {
            return string.Empty;
        }

        try
        {
            var completed = await Task.WhenAny(stderr, Task.Delay(TimeSpan.FromSeconds(1)))
                .ConfigureAwait(false);
            if (!ReferenceEquals(completed, stderr))
            {
                return string.Empty;
            }

            return (await stderr.ConfigureAwait(false)).Trim();
        }
        catch (Exception exception)
        {
            _logger?.LogDebug(exception, "进程插件 stderr 读取异常：{PluginId}", _pluginId);
            return string.Empty;
        }
    }

    private void Report(
        Exception exception,
        string operation,
        IReadOnlyDictionary<string, string>? attributes = null)
    {
        _reporter?.Report(exception, new ErrorContext
        {
            Source = ErrorSource.Process,
            PluginId = _pluginId,
            ComponentId = "ProcessPlugin",
            Operation = operation,
            Attributes = attributes,
        });
    }

    private bool IsAllowed(string executablePath)
    {
        if (_options.AllowedExecutables.Count == 0)
        {
            return false;
        }

        var fullPath = Path.GetFullPath(executablePath);
        var fileName = Path.GetFileName(fullPath);
        return _options.AllowedExecutables.Any(entry =>
            string.Equals(Path.GetFullPath(entry), fullPath, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(entry), fileName, StringComparison.OrdinalIgnoreCase));
    }
}
