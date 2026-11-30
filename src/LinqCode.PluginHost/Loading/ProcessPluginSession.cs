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
internal sealed partial class ProcessPluginSession : IAsyncDisposable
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
}
