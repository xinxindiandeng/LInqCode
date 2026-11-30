using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Chat;

public sealed partial class AiChatService : IAiAssistant
{
// 消息装配：历史从后往前按「条数 + 字符预算」双向夹取，最后反序拼成 System/History/User。
    private List<ChatMessage> BuildMessages(AiChatRequest request, string systemPrompt)
    {
        if (string.IsNullOrWhiteSpace(request.UserMessage))
        {
            throw new AiException(AiErrorCodes.InvalidRequest, "消息不能为空");
        }

        if (systemPrompt.Length + request.UserMessage.Length > _options.MaxContextChars)
        {
            throw new AiException(
                AiErrorCodes.RequestTooLarge,
                $"上下文超过 {_options.MaxContextChars} 字符上限");
        }

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, systemPrompt),
        };

        var history = request.History ?? [];
        var budget = _options.MaxContextChars - systemPrompt.Length - request.UserMessage.Length;
        var selected = new List<ChatMessage>();
        var used = 0;
        for (var index = history.Count - 1;
             index >= 0 && selected.Count < _options.MaxHistoryMessages;
             index--)
        {
            var message = history[index];
            if (string.IsNullOrWhiteSpace(message.Content))
            {
                continue;
            }

            if (used + message.Content.Length > budget)
            {
                break;
            }

            used += message.Content.Length;
            selected.Add(new ChatMessage(ToRole(message.Role), message.Content));
        }

        selected.Reverse();
        messages.AddRange(selected);
        messages.Add(new ChatMessage(ChatRole.User, request.UserMessage));
        return messages;
    }

    private static ChatRole ToRole(string role) => role.ToUpperInvariant() switch
    {
        "SYSTEM" => ChatRole.System,
        "ASSISTANT" => ChatRole.Assistant,
        "TOOL" => ChatRole.Tool,
        _ => ChatRole.User,
    };
}