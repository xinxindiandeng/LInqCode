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
    // 命令：发给插件并等响应；超时或崩溃时补一次取消，避免插件侧留半截工作。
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
}
