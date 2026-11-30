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

internal sealed partial class ProcessPluginSession : IAsyncDisposable
{
    // 崩溃处理：判是不是进程已死 → 造带 stderr 的异常 → 停进程 → 收两路输出。四段共用同一个 stderr 任务。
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
}
