using System.Text;
using System.Text.Json.Nodes;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

internal sealed partial class DapClient : IAsyncDisposable
{
    // 分发：事件循环从 channel 取消息，按类型分给事件或响应。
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
}
