using System.Text;
using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

internal sealed partial class DapClient : IAsyncDisposable
{
    // 关闭：取消、等两路循环退出、把所有 pending 置失败。漏掉 FailPending 就是永久挂起的 await。
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
        {
            _cts.Cancel();
            FailPending(new DebugSessionException("调试会话已关闭。") { Code = DebugErrorCodes.Protocol });
            _events.Writer.TryComplete();
        }

        if (Volatile.Read(ref _activeRequests) == 0)
        {
            _drained.TrySetResult();
        }

        // 等在途请求从写锁里退出；连接已断开，写操作会很快失败，这里只兜底避免 Dispose 永久挂起。
        try
        {
            await _drained.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }

        if (_readLoop is not null)
        {
            try
            {
                await _readLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        if (_eventLoop is not null)
        {
            try
            {
                await _eventLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _cts.Dispose();
        _writeLock.Dispose();
    }

    private void FailPending(Exception error)
    {
        List<TaskCompletionSource<JsonNode?>> pending;
        lock (_pending)
        {
            pending = _pending.Values.ToList();
            _pending.Clear();
        }

        foreach (var completion in pending)
        {
            completion.TrySetException(error);
        }
    }
}
