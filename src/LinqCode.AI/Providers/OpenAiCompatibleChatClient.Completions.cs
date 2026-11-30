using System.Text.Json;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Providers;

// 非流式一次问答：一次 POST 拿完整 JSON，把 message 里的文本、推理、工具调用摊成 AIContent。
public sealed partial class OpenAiCompatibleChatClient
{

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return GetResponseCoreAsync(messages, options, cancellationToken);
    }

    private async Task<ChatResponse> GetResponseCoreAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken cancellationToken)
    {
        var body = BuildRequest(messages, options, stream: false);
        using var response = await SendAsync(body, "application/json", cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        ThrowIfError(document.RootElement);

        var choice = FirstChoice(document.RootElement) ?? throw Protocol("响应缺少 choices");
        var contents = new List<AIContent>();
        string? finishReason = null;
        if (TryGetProperty(choice, "message", out var message))
        {
            if (TryGetProperty(message, "content", out var content) &&
                content.ValueKind == JsonValueKind.String &&
                content.GetString() is { Length: > 0 } text)
            {
                contents.Add(new TextContent(text));
            }

            if (TryGetProperty(message, "reasoning_content", out var reasoning) &&
                reasoning.ValueKind == JsonValueKind.String &&
                reasoning.GetString() is { Length: > 0 } reasoningText)
            {
                contents.Add(new TextReasoningContent(reasoningText));
            }

            if (TryGetProperty(message, "tool_calls", out var toolCalls) &&
                toolCalls.ValueKind == JsonValueKind.Array)
            {
                foreach (var toolCall in toolCalls.EnumerateArray())
                {
                    var call = ParseToolCall(toolCall);
                    if (call is not null)
                    {
                        contents.Add(call);
                    }
                }
            }
        }

        if (TryGetProperty(choice, "finish_reason", out var finish) &&
            finish.ValueKind == JsonValueKind.String)
        {
            finishReason = finish.GetString();
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
        {
            FinishReason = ToFinishReason(finishReason),
            ModelId = _model,
            RawRepresentation = document.RootElement.Clone(),
        };
    }

    private static FunctionCallContent? ParseToolCall(JsonElement item)
    {
        if (!TryGetProperty(item, "function", out var function) ||
            !TryGetProperty(function, "name", out var name) ||
            name.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var callId = TryGetProperty(item, "id", out var id) && id.ValueKind == JsonValueKind.String
            ? id.GetString() ?? string.Empty
            : string.Empty;
        var argumentsJson = TryGetProperty(function, "arguments", out var arguments) &&
            arguments.ValueKind == JsonValueKind.String
            ? arguments.GetString()
            : null;

        return CreateCall(callId, name.GetString()!, argumentsJson);
    }
}