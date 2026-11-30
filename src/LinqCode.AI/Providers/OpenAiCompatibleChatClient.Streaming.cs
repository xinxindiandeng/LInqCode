using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Providers;

// 流式问答（SSE）：逐行读 data:，边到边 yield；tool_calls 按 index 累积分片后再整体吐出。
public sealed partial class OpenAiCompatibleChatClient
{

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var body = BuildRequest(messages, options, stream: true);
        using var response = await SendAsync(body, "text/event-stream", cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var pendingCalls = new SortedDictionary<int, ToolCallAccumulator>();
        string? finishReason = null;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var payload = line[5..].Trim();
            if (payload.Length == 0)
            {
                continue;
            }

            if (payload == "[DONE]")
            {
                break;
            }

            using var document = ParsePayload(payload);
            ThrowIfError(document.RootElement);
            var choice = FirstChoice(document.RootElement);
            if (choice is not { } element)
            {
                continue;
            }

            if (TryGetProperty(element, "delta", out var delta))
            {
                if (TryGetProperty(delta, "content", out var content) &&
                    content.ValueKind == JsonValueKind.String &&
                    content.GetString() is { Length: > 0 } text)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, text);
                }

                if (TryGetProperty(delta, "reasoning_content", out var reasoning) &&
                    reasoning.ValueKind == JsonValueKind.String &&
                    reasoning.GetString() is { Length: > 0 } reasoningText)
                {
                    yield return new ChatResponseUpdate(
                        ChatRole.Assistant,
                        [new TextReasoningContent(reasoningText)]);
                }

                if (TryGetProperty(delta, "tool_calls", out var toolCalls) &&
                    toolCalls.ValueKind == JsonValueKind.Array)
                {
                    AccumulateToolCalls(toolCalls, pendingCalls);
                }
            }

            if (TryGetProperty(element, "finish_reason", out var finish) &&
                finish.ValueKind == JsonValueKind.String)
            {
                finishReason = finish.GetString();
            }
        }

        if (pendingCalls.Count > 0)
        {
            var contents = new List<AIContent>(pendingCalls.Count);
            foreach (var accumulator in pendingCalls.Values)
            {
                if (accumulator.Name is not null)
                {
                    contents.Add(accumulator.ToContent());
                }
            }

            if (contents.Count > 0)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, contents);
            }
        }

        yield return new ChatResponseUpdate
        {
            Role = ChatRole.Assistant,
            FinishReason = ToFinishReason(finishReason),
        };
    }

    private static void AccumulateToolCalls(
        JsonElement toolCalls,
        SortedDictionary<int, ToolCallAccumulator> pending)
    {
        foreach (var item in toolCalls.EnumerateArray())
        {
            if (!TryGetProperty(item, "index", out var index) ||
                !index.TryGetInt32(out var position))
            {
                position = pending.Count;
            }

            if (!pending.TryGetValue(position, out var accumulator))
            {
                accumulator = new ToolCallAccumulator();
                pending[position] = accumulator;
            }

            if (TryGetProperty(item, "id", out var id) && id.ValueKind == JsonValueKind.String)
            {
                accumulator.CallId = id.GetString();
            }

            if (TryGetProperty(item, "function", out var function))
            {
                if (TryGetProperty(function, "name", out var name) &&
                    name.ValueKind == JsonValueKind.String)
                {
                    accumulator.Name = name.GetString();
                }

                if (TryGetProperty(function, "arguments", out var arguments) &&
                    arguments.ValueKind == JsonValueKind.String)
                {
                    accumulator.Arguments.Append(arguments.GetString());
                }
            }
        }
    }

    private sealed class ToolCallAccumulator
    {
        public string? CallId { get; set; }

        public string? Name { get; set; }

        public StringBuilder Arguments { get; } = new();

        public FunctionCallContent ToContent() =>
            CreateCall(CallId ?? string.Empty, Name!, Arguments.ToString());
    }
}