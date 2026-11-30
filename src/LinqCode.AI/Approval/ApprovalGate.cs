using LinqCode.Abstractions.Ai;

namespace LinqCode.AI.Approval;

/// <summary>写操作审批门；没有 UI 提示时默认拒绝，避免无人值守下自动改脚本。</summary>
public sealed class ApprovalGate
{
    private readonly IAiApprovalPrompt? _prompt;
    private readonly HashSet<string> _sessionAllowed = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ApprovalGate(IAiApprovalPrompt? prompt = null)
    {
        _prompt = prompt;
    }

    public async Task<AiApprovalDecision> RequestAsync(
        AiApprovalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.IsWrite)
        {
            return AiApprovalDecision.Allowed;
        }

        lock (_gate)
        {
            if (_sessionAllowed.Contains(request.ToolName))
            {
                return AiApprovalDecision.Allowed;
            }
        }

        if (_prompt is null)
        {
            return AiApprovalDecision.Denied;
        }

        var decision = await _prompt.RequestAsync(request, cancellationToken).ConfigureAwait(false);
        if (decision == AiApprovalDecision.AllowedForSession)
        {
            lock (_gate)
            {
                _sessionAllowed.Add(request.ToolName);
            }
        }

        return decision;
    }
}

/// <summary>无 UI 环境下的默认策略：拒绝一切写操作。</summary>
public sealed class DenyAllApprovalPrompt : IAiApprovalPrompt
{
    public Task<AiApprovalDecision> RequestAsync(
        AiApprovalRequest request,
        CancellationToken cancellationToken) =>
        Task.FromResult(AiApprovalDecision.Denied);
}