using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public sealed partial class DapDebugSession
{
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

        // 临时断点的下发/撤销都是链上的后台任务，它们还会读 _cts.Token；必须等它们退出再释放 CTS。
        var refreshDrained = await WaitQuietlyAsync(_transientRefresh).ConfigureAwait(false);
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
}
