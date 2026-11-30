using System.Text;
using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

internal sealed partial class DapClient : IAsyncDisposable
{
    // 读取：内容长度头 → 正文 → 行读。缓冲区状态由 _bufferOffset/_bufferLength 维护，三段共享。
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
