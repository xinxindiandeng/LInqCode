using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Providers;

// 协议原语：payload 解析、error 块、choices 取值、finish_reason 映射与异常工厂。
public sealed partial class OpenAiCompatibleChatClient
{

    private static FunctionCallContent CreateCall(string callId, string name, string? argumentsJson)
    {
        IDictionary<string, object?> arguments;
        try
        {
            arguments = string.IsNullOrWhiteSpace(argumentsJson)
                ? new Dictionary<string, object?>(StringComparer.Ordinal)
                : JsonSerializer.Deserialize<Dictionary<string, object?>>(argumentsJson) ??
                    new Dictionary<string, object?>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            arguments = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["raw"] = argumentsJson,
            };
        }

        return new FunctionCallContent(callId, name, arguments);
    }

    private static JsonDocument ParsePayload(string payload)
    {
        try
        {
            return JsonDocument.Parse(payload);
        }
        catch (JsonException exception)
        {
            throw new AiException(AiErrorCodes.ProtocolError, "AI 流式响应不是合法 JSON", exception);
        }
    }

    private static void ThrowIfError(JsonElement root)
    {
        if (!TryGetProperty(root, "error", out var error) || error.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        var message = TryGetProperty(error, "message", out var value) &&
            value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
        throw new AiException(
            AiErrorCodes.ProviderError,
            Redactor.Redact(message ?? "AI 服务返回错误"));
    }

    private static JsonElement? FirstChoice(JsonElement root)
    {
        if (!TryGetProperty(root, "choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            return null;
        }

        return choices[0];
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static ChatFinishReason? ToFinishReason(string? value) => value switch
    {
        "stop" => ChatFinishReason.Stop,
        "tool_calls" => ChatFinishReason.ToolCalls,
        "length" => ChatFinishReason.Length,
        "content_filter" => ChatFinishReason.ContentFilter,
        _ => null,
    };

    private static AiException Protocol(string message) =>
        new(AiErrorCodes.ProtocolError, message);
}