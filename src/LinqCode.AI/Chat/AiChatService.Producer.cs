using System.Threading.Channels;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LinqCode.AI.Chat;

public sealed partial class AiChatService : IAiAssistant
{
// 生产者：把工具循环的异常翻译成 AiFailed 事件并上报，正常则写 AiCompleted。
    private async Task ProduceAsync(
        ChannelWriter<AiChatEvent> writer,
        AiChatRequest request,
        bool allowTools,
        bool includeGuidance,
        CancellationToken outerToken,
        CancellationToken timeoutToken)
    {
        try
        {
            var systemPrompt = includeGuidance
                ? await BuildSystemPromptAsync(request, timeoutToken).ConfigureAwait(false)
                : request.SystemPrompt ?? _options.SystemPrompt ?? DefaultSystemPrompt;
            var messages = BuildMessages(request, systemPrompt);
            var client = await _provider.GetAsync(timeoutToken).ConfigureAwait(false);
            var profile = _settings?.Current.ActiveProfile;
            var functions = allowTools && _tools is not null
                ? _tools.Tools.OfType<AIFunction>().ToList()
                : [];
            if (allowTools && _mcp is not null)
            {
                try
                {
                    functions.AddRange(await _mcp.GetFunctionsAsync(timeoutToken).ConfigureAwait(false));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogWarning(
                        "MCP 工具加载失败：{Error}",
                        Redactor.Redact(exception.Message));
                }
            }

            var functionsByName = functions.ToDictionary(
                function => function.Name,
                StringComparer.OrdinalIgnoreCase);

            var finishReason = await RunToolLoopAsync(
                writer,
                client,
                messages,
                functions,
                functionsByName,
                profile,
                timeoutToken).ConfigureAwait(false);

            writer.TryWrite(new AiCompleted(finishReason));
        }
        catch (OperationCanceledException)
        {
            if (!outerToken.IsCancellationRequested)
            {
                writer.TryWrite(new AiFailed(AiErrorCodes.Timeout, "AI 请求超时"));
            }
        }
        catch (AiException exception)
        {
            Report(exception, request);
            writer.TryWrite(new AiFailed(exception.Code, Redactor.Redact(exception.Message)));
        }
        catch (Exception exception)
        {
            Report(exception, request);
            writer.TryWrite(new AiFailed(
                AiErrorCodes.ProviderError,
                Redactor.Redact(exception.Message)));
        }
        finally
        {
            writer.TryComplete();
        }
    }

    private void Report(Exception exception, AiChatRequest request)
    {
        _logger.LogWarning(
            "AI 请求失败：{ExceptionType}；{Message}；{Script}",
            exception.GetType().Name,
            Redactor.Redact(exception.Message),
            Redactor.DescribeScript(request.UserMessage));
        _reporter?.Report(exception, new ErrorContext
        {
            Source = ErrorSource.Ai,
            Severity = ErrorSeverity.Warning,
            ComponentId = nameof(AiChatService),
            ModuleId = ModuleId,
            Operation = "Chat",
            IsExpected = true,
        });
    }
}