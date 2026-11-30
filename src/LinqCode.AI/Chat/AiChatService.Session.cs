using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.InlineEdit;
using LinqCode.AI.Safety;

namespace LinqCode.AI.Chat;

public sealed partial class AiChatService : IAiAssistant
{
// 会话入口与流泵：一次问答怎么起、怎么停（abandon + timeout 双令牌），以及只取全文的提案路径。
    public async Task<AiEditProposal?> ProposeEditAsync(
        AiEditRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var prompt = new AiChatRequest(
            $"Instruction:\n{request.Instruction}\n\nCurrent script:\n{request.CurrentScript}",
            "Return only the complete updated C# script. Do not use Markdown fences and do not explain.",
            null);

        var text = new StringBuilder();
        await foreach (var item in StreamAsync(
            prompt,
            allowTools: false,
            includeGuidance: false,
            cancellationToken).ConfigureAwait(false))
        {
            switch (item)
            {
                case AiTextDelta delta:
                    text.Append(delta.Text);
                    break;
                case AiFailed failed:
                    throw new AiException(failed.ErrorCode, failed.Message);
            }
        }

        if (text.Length == 0)
        {
            return null;
        }

        var proposed = text.ToString();
        if (proposed.Length > _options.MaxProposalBytes)
        {
            throw new AiException(
                AiErrorCodes.RequestTooLarge,
                $"提案超过 {_options.MaxProposalBytes} 字符上限");
        }

        var proposal = new AiEditProposal(
            request.DocumentId,
            request.DocumentVersion,
            request.ContentHash,
            request.CurrentScript,
            proposed,
            DiffService.Compute(request.CurrentScript, proposed));
        _edits?.Publish(proposal);
        return proposal;
    }

    private async IAsyncEnumerable<AiChatEvent> StreamAsync(
        AiChatRequest request,
        bool allowTools,
        bool includeGuidance,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = _settings?.Current.ActiveProfile;
        var timeoutSpan = profile is { RequestTimeoutSeconds: > 0 }
            ? TimeSpan.FromSeconds(profile.RequestTimeoutSeconds)
            : _options.RequestTimeout;
        // 三者联动：调用方取消、超时、以及消费者提前退出时的 abandon。
        // 缺了 abandon，foreach 提前 break 后 producer 会一直跑到请求超时，finally 空等数十秒。
        using var abandon = new CancellationTokenSource();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, abandon.Token);
        timeout.CancelAfter(timeoutSpan);

        var channel = Channel.CreateUnbounded<AiChatEvent>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
        });
        var producer = ProduceAsync(
            channel.Writer,
            request,
            allowTools,
            includeGuidance,
            cancellationToken,
            timeout.Token);
        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
        finally
        {
            // 先让 producer 看到取消（正常读完时它对已取消的 token 无感），再等待其收尾。
            abandon.Cancel();
            await producer.ConfigureAwait(false);
        }
    }
}