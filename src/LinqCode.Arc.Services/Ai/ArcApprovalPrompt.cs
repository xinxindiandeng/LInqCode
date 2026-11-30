using LinqCode.Abstractions.Ai;

namespace LinqCode.Arc.Services.Ai;

/// <summary>写操作审批：壳层可挂一个确认对话框；没有挂时按拒绝处理。</summary>
public sealed class ArcApprovalPrompt : IAiApprovalPrompt
{
    public Func<AiApprovalRequest, CancellationToken, Task<AiApprovalDecision>>? Handler { get; set; }

    public Task<AiApprovalDecision> RequestAsync(
        AiApprovalRequest request,
        CancellationToken cancellationToken) =>
        Handler is null
            ? Task.FromResult(AiApprovalDecision.Denied)
            : Handler(request, cancellationToken);
}
