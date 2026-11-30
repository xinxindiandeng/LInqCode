using LinqCode.Abstractions.Ai;
using Microsoft.Extensions.Logging;

namespace LinqCode.AI.InlineEdit;

/// <summary>接受提案前重新核对文档 id/版本/哈希，避免覆盖生成后产生的用户输入。</summary>
public sealed class EditProposalService : IAiEditApplier
{
    private readonly IScriptWorkspace _workspace;
    private readonly ILogger<EditProposalService> _logger;
    private readonly object _gate = new();
    private AiEditProposal? _pending;

    public EditProposalService(
        IScriptWorkspace workspace,
        ILogger<EditProposalService> logger)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public event EventHandler<AiEditProposal>? ProposalReady;

    public AiEditProposal? Pending
    {
        get
        {
            lock (_gate)
            {
                return _pending;
            }
        }
    }

    public void Publish(AiEditProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        lock (_gate)
        {
            _pending = proposal;
        }

        _logger.LogInformation(
            "AI 提案就绪：{DocumentId} v{Version}，{Bytes} 字符",
            proposal.DocumentId,
            proposal.BaseVersion,
            proposal.ProposedText.Length);
        ProposalReady?.Invoke(this, proposal);
    }

    public async Task<AiEditApplyResult> AcceptAsync(
        AiEditProposal proposal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var current = _workspace.Current;
        if (current is null || !Matches(proposal, current.Document.Code))
        {
            return new AiEditApplyResult(
                false,
                AiErrorCodes.StaleDocument,
                "文档已变化，请重新生成提案");
        }

        await _workspace.ApplyTextAsync(proposal.ProposedText, cancellationToken).ConfigureAwait(false);
        Clear(proposal);
        return new AiEditApplyResult(true);
    }

    public void Reject(AiEditProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        Clear(proposal);
    }

    private bool Matches(AiEditProposal proposal, string currentText)
    {
        return string.Equals(proposal.DocumentId, _workspace.DocumentId, StringComparison.Ordinal) &&
            proposal.BaseVersion == _workspace.Version &&
            string.Equals(proposal.BaseHash, _workspace.ContentHash, StringComparison.Ordinal) &&
            string.Equals(proposal.OriginalText, currentText, StringComparison.Ordinal);
    }

    private void Clear(AiEditProposal proposal)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_pending, proposal))
            {
                _pending = null;
            }
        }
    }
}