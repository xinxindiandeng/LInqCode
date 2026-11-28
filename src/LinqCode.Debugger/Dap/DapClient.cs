using System.Text;
using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

internal static class DapJson
{
    public static string? String(JsonNode? body, string name) =>
        body?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static int? Int(JsonNode? body, string name) =>
        body?[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    public static bool Bool(JsonNode? body, string name) =>
        body?[name] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    public static JsonArray? Array(JsonNode? body, string name) => body?[name] as JsonArray;
}

/// <summary>DAP 帧协议：Content-Length 头 + UTF-8 JSON。请求与响应按 seq 关联，事件走独立队列。</summary>
internal sealed class DapClient : IAsyncDisposable
{
    private const int MaxMessageBytes = 32 * 1024 * 1024;
    // 单请求兜底超时：DAP 请求都是快速响应型（长等待靠 stopped 事件），适配器卡死时不能无限挂起。
    private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(30);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly Dictionary<int, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly byte[] _buffer = new byte[8192];
    private readonly System.Threading.Channels.Channel<(string Event, JsonNode? Body)> _events =
        System.Threading.Channels.Channel.CreateUnbounded<(string, JsonNode?)>(
            new System.Threading.Channels.UnboundedChannelOptions { SingleReader = true });

    private int _bufferOffset;
    private int _bufferLength;
    private int _sequence;
    private int _closed;
    private int _activeRequests;
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _readLoop;
    private Task? _eventLoop;

    public DapClient(Stream input, Stream output)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _output = output ?? throw new ArgumentNullException(nameof(output));
    }

    public event Func<string, JsonNode?, Task>? EventReceived;

    public event Action? Closed;

    public void Start()
    {
        _readLoop = Task.Run(ReadLoopAsync);
        _eventLoop = Task.Run(EventLoopAsync);
    }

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

    private async Task ReadLoopAsync()
    {
        Exception? failure = null;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var body = await ReadMessageAsync(_cts.Token).ConfigureAwait(false);
                if (body is null)
                {
                    break;
                }

                Dispatch(body);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            if (Interlocked.Exchange(ref _closed, 1) == 0)
            {
                DebugSessionException error;
                if (failure is DebugSessionException sessionError)
                {
                    error = sessionError;
                }
                else if (failure is null)
                {
                    error = new DebugSessionException("调试适配器已退出。") { Code = DebugErrorCodes.Protocol };
                }
                else
                {
                    error = new DebugSessionException("调试适配器连接已断开。", failure) { Code = DebugErrorCodes.Protocol };
                }

                FailPending(error);
                _events.Writer.TryComplete();
                Closed?.Invoke();
            }
        }
    }

    private async Task EventLoopAsync()
    {
        await foreach (var (name, body) in _events.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                var handler = EventReceived;
                if (handler is not null)
                {
                    await handler.Invoke(name, body).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"DAP 事件处理失败 {name}: {ex}");
            }
        }
    }

    private void Dispatch(JsonNode? message)
    {
        if (message is not JsonObject)
        {
            return;
        }

        switch (DapJson.String(message, "type"))
        {
            case "response":
                DispatchResponse(message);
                break;
            case "event":
                var name = DapJson.String(message, "event");
                if (!string.IsNullOrEmpty(name))
                {
                    _events.Writer.TryWrite((name, message["body"]));
                }

                break;
        }
    }

    private void DispatchResponse(JsonNode message)
    {
        var requestSequence = DapJson.Int(message, "request_seq");
        TaskCompletionSource<JsonNode?>? completion = null;
        if (requestSequence is { } sequence)
        {
            lock (_pending)
            {
                _pending.TryGetValue(sequence, out completion);
            }
        }

        if (completion is null)
        {
            return;
        }

        if (DapJson.Bool(message, "success"))
        {
            completion.TrySetResult(message["body"]);
            return;
        }

        var detail = DapJson.String(message["body"], "message")
            ?? DapJson.String(message, "message")
            ?? "调试适配器返回失败。";
        completion.TrySetException(new DebugSessionException(detail) { Code = DebugErrorCodes.Protocol });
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

    private async Task<JsonNode?> ReadMessageAsync(CancellationToken cancellationToken)
    {
        var length = -1;
        while (true)
        {
            var line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                return null;
            }

            if (line.Length == 0)
            {
                break;
            }

            var separator = line.IndexOf(':', StringComparison.Ordinal);
            if (separator > 0
                && line[..separator].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(
                    line[(separator + 1)..].Trim(),
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var parsed))
            {
                length = parsed;
            }
        }

        if (length < 0 || length > MaxMessageBytes)
        {
            throw new DebugSessionException($"DAP 消息长度非法：{length.ToString(System.Globalization.CultureInfo.InvariantCulture)}。")
            {
                Code = DebugErrorCodes.Protocol,
            };
        }

        var body = new byte[length];
        var read = 0;
        while (read < length)
        {
            if (_bufferOffset < _bufferLength)
            {
                var available = Math.Min(length - read, _bufferLength - _bufferOffset);
                Array.Copy(_buffer, _bufferOffset, body, read, available);
                _bufferOffset += available;
                read += available;
                continue;
            }

            _bufferOffset = 0;
            _bufferLength = await _input.ReadAsync(_buffer, cancellationToken).ConfigureAwait(false);
            if (_bufferLength == 0)
            {
                return null;
            }
        }

        return JsonNode.Parse(body.AsSpan());
    }

    private async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        var line = new StringBuilder(64);
        while (true)
        {
            if (_bufferOffset >= _bufferLength)
            {
                _bufferOffset = 0;
                _bufferLength = await _input.ReadAsync(_buffer, cancellationToken).ConfigureAwait(false);
                if (_bufferLength == 0)
                {
                    return line.Length == 0 ? null : line.ToString();
                }
            }

            var value = _buffer[_bufferOffset++];
            if (value == '\n')
            {
                if (line.Length > 0 && line[^1] == '\r')
                {
                    line.Length--;
                }

                return line.ToString();
            }

            line.Append((char)value);
        }
    }
}
