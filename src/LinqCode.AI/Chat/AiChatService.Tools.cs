using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Chat;

public sealed partial class AiChatService : IAiAssistant
{
// 工具循环：一轮流式响应 → 收集 FunctionCallContent → 逐个调用 → 回填 Tool 消息，直到无调用或触顶。
    private async Task<string?> RunToolLoopAsync(
        ChannelWriter<AiChatEvent> writer,
        IChatClient client,
        List<ChatMessage> messages,
        IReadOnlyList<AIFunction> functions,
        IReadOnlyDictionary<string, AIFunction> functionsByName,
        AiProfile? profile,
        CancellationToken cancellationToken)
    {
        var maxToolCalls = Math.Max(1, _options.MaxToolCalls);
        var usedToolCalls = 0;
        string? finishReason = null;

        for (var round = 0; round <= maxToolCalls + 1; round++)
        {
            var toolsAllowed = functions.Count > 0 && usedToolCalls < maxToolCalls;
            var chatOptions = new ChatOptions
            {
                ModelId = profile?.Model ?? _options.Model,
                MaxOutputTokens = profile?.MaxOutputTokens ?? _options.MaxOutputTokens,
                // 留空不发送温度，兼容仅在服务默认温度下返回 reasoning 的模型。
                Temperature = profile is null ? _options.Temperature : profile.Temperature,
                Tools = toolsAllowed ? [.. functions] : null,
            };

            var assistantContents = new List<AIContent>();
            var text = new StringBuilder();
            var calls = new List<FunctionCallContent>();
            var seenCalls = new HashSet<string>(StringComparer.Ordinal);

            await foreach (var update in client.GetStreamingResponseAsync(
                messages,
                chatOptions,
                cancellationToken).ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    text.Append(update.Text);
                    writer.TryWrite(new AiTextDelta(update.Text));
                }

                foreach (var reasoning in update.Contents.OfType<TextReasoningContent>())
                {
                    if (!string.IsNullOrEmpty(reasoning.Text))
                    {
                        writer.TryWrite(new AiReasoningDelta(reasoning.Text));
                    }
                }

                foreach (var call in update.Contents.OfType<FunctionCallContent>())
                {
                    var key = call.CallId ?? call.Name;
                    if (seenCalls.Add(key))
                    {
                        calls.Add(call);
                    }
                }

                if (update.FinishReason is { } finish)
                {
                    finishReason = finish.Value;
                }
            }

            if (text.Length > 0)
            {
                assistantContents.Add(new TextContent(text.ToString()));
            }

            assistantContents.AddRange(calls);
            if (assistantContents.Count > 0)
            {
                messages.Add(new ChatMessage(ChatRole.Assistant, assistantContents));
            }

            if (calls.Count == 0)
            {
                return finishReason;
            }

            foreach (var call in calls)
            {
                writer.TryWrite(new AiToolCallEvent(
                    call.Name,
                    JsonSerializer.Serialize(call.Arguments)));

                if (usedToolCalls >= maxToolCalls)
                {
                    const string limit = "Tool call limit reached; not executed.";
                    writer.TryWrite(new AiToolResultEvent(
                        call.CallId ?? string.Empty,
                        call.Name,
                        false,
                        limit));
                    messages.Add(ToolMessage(call, limit));
                    continue;
                }

                usedToolCalls++;
                var (success, result) = await InvokeToolAsync(
                    call,
                    functionsByName,
                    cancellationToken).ConfigureAwait(false);
                writer.TryWrite(new AiToolResultEvent(
                    call.CallId ?? string.Empty,
                    call.Name,
                    success,
                    Summarize(result)));
                messages.Add(ToolMessage(call, result));
            }
        }

        return finishReason;
    }

    private static async Task<(bool Success, string Result)> InvokeToolAsync(
        FunctionCallContent call,
        IReadOnlyDictionary<string, AIFunction> functionsByName,
        CancellationToken cancellationToken)
    {
        if (!functionsByName.TryGetValue(call.Name, out var function))
        {
            return (false, $"Unknown tool: {call.Name}");
        }

        try
        {
            var arguments = new AIFunctionArguments(call.Arguments);
            var result = await function.InvokeAsync(arguments, cancellationToken).ConfigureAwait(false);
            return (true, result as string ?? JsonSerializer.Serialize(result));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return (false, $"Tool failed: {Redactor.Redact(exception.Message)}");
        }
    }

    private static ChatMessage ToolMessage(FunctionCallContent call, string result) =>
        new(ChatRole.Tool, [new FunctionResultContent(call.CallId ?? string.Empty, result)]);

    private static string Summarize(string result) =>
        result.Length <= 300 ? result : result[..300] + "…";
}