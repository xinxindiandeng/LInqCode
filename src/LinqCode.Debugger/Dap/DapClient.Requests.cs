using System.Text;
using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

internal sealed partial class DapClient : IAsyncDisposable
{
    // 请求：登记 pending → 写一行 JSON → 等响应（带超时）。写与登记必须在同一把序号锁语义下。
    public async Task<JsonNode?> SendRequestAsync(
        string command,
        JsonNode? arguments,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(command);

        // 先登记再检查关闭：DisposeAsync 只有在在途请求全部退出后才释放写锁与 CTS。
        var sequence = 0;
        Interlocked.Increment(ref _activeRequests);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DefaultRequestTimeout);
        try
        {
            if (Volatile.Read(ref _closed) != 0)
            {
                throw new DebugSessionException("调试适配器连接已关闭。") { Code = DebugErrorCodes.Protocol };
            }

            sequence = Interlocked.Increment(ref _sequence);
            var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_pending)
            {
                _pending[sequence] = completion;
            }

            using var registration = timeout.Token.Register(static state =>
                ((TaskCompletionSource<JsonNode?>)state!).TrySetCanceled(), completion);

            var request = new JsonObject
            {
                ["seq"] = sequence,
                ["type"] = "request",
                ["command"] = command,
            };
            if (arguments is not null)
            {
                request["arguments"] = arguments;
            }

            try
            {
                await WriteMessageAsync(request.ToJsonString(), cancellationToken).ConfigureAwait(false);
                return await completion.Task.ConfigureAwait(false);
            }
            finally
            {
                lock (_pending)
                {
                    _pending.Remove(sequence);
                }
            }
        }
        finally
        {
            if (Interlocked.Decrement(ref _activeRequests) == 0)
            {
                _drained.TrySetResult();
            }
        }
    }

    private async Task WriteMessageAsync(string json, CancellationToken cancellationToken)
    {
        var body = Utf8.GetBytes(json);
        var header = Encoding.ASCII.GetBytes(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Content-Length: {body.Length}\r\n\r\n"));
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await _output.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
