using System.Text.Json;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Providers;

// 请求体序列化：Utf8JsonWriter 直写，避免中间对象分配；消息角色与工具调用的线上格式在此定型。
public sealed partial class OpenAiCompatibleChatClient
{

    private byte[] BuildRequest(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        bool stream)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", options?.ModelId ?? _model);
            writer.WriteBoolean("stream", stream);
            writer.WriteNumber("max_tokens", options?.MaxOutputTokens ?? 2048);

            if (options?.Temperature is { } temperature)
            {
                writer.WriteNumber("temperature", temperature);
            }

            writer.WriteStartArray("messages");
            foreach (var message in messages)
            {
                WriteMessage(writer, message);
            }

            writer.WriteEndArray();

            var tools = options?.Tools?
                .OfType<AIFunctionDeclaration>()
                .ToArray() ?? [];
            if (tools.Length > 0)
            {
                writer.WriteStartArray("tools");
                foreach (var tool in tools)
                {
                    writer.WriteStartObject();
                    writer.WriteString("type", "function");
                    writer.WriteStartObject("function");
                    writer.WriteString("name", tool.Name);
                    if (!string.IsNullOrWhiteSpace(tool.Description))
                    {
                        writer.WriteString("description", tool.Description);
                    }

                    writer.WritePropertyName("parameters");
                    if (tool.JsonSchema.ValueKind == JsonValueKind.Undefined)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("type", "object");
                        writer.WriteEndObject();
                    }
                    else
                    {
                        tool.JsonSchema.WriteTo(writer);
                    }

                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void WriteMessage(Utf8JsonWriter writer, ChatMessage message)
    {
        var calls = message.Contents.OfType<FunctionCallContent>().ToArray();
        var result = message.Contents.OfType<FunctionResultContent>().FirstOrDefault();
        writer.WriteStartObject();
        writer.WriteString("role", result is not null ? "tool" : ToWireRole(message.Role));

        var text = message.Text;
        if (!string.IsNullOrEmpty(text))
        {
            writer.WriteString("content", text);
        }
        else if (calls.Length == 0 && result is null)
        {
            writer.WriteString("content", string.Empty);
        }
        else
        {
            writer.WriteNull("content");
        }

        if (result is not null)
        {
            writer.WriteString("tool_call_id", result.CallId);
        }

        if (calls.Length > 0)
        {
            writer.WriteStartArray("tool_calls");
            foreach (var call in calls)
            {
                writer.WriteStartObject();
                writer.WriteString("id", call.CallId);
                writer.WriteString("type", "function");
                writer.WriteStartObject("function");
                writer.WriteString("name", call.Name);
                writer.WriteString("arguments", JsonSerializer.Serialize(call.Arguments));
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static string ToWireRole(ChatRole role)
    {
        if (role == ChatRole.System)
        {
            return "system";
        }

        if (role == ChatRole.Assistant)
        {
            return "assistant";
        }

        if (role == ChatRole.Tool)
        {
            return "tool";
        }

        return "user";
    }
}