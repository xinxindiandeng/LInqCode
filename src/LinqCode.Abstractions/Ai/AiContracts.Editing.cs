using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Semantic;

namespace LinqCode.Abstractions.Ai;

// 编辑：改动请求 → 差异块 → 审批提示 → 决定 → 应用结果。审批与应用的契约要一起看，否则会出现「用户点了接受却没生效」。
public sealed record AiEditRequest(
    string Instruction,
    string CurrentScript,
    string DocumentId,
    int DocumentVersion,
    string ContentHash);

public sealed record AiEditProposal(
    string DocumentId,
    int BaseVersion,
    string BaseHash,
    string OriginalText,
    string ProposedText,
    IReadOnlyList<AiDiffHunk> Hunks);

/// <summary>行级差异；Start 为 0 基行号，Length 为受影响行数。</summary>
public sealed record AiDiffHunk(
    int OldStart,
    int OldLength,
    int NewStart,
    int NewLength,
    string OldText,
    string NewText);

public interface IAiApprovalPrompt
{
    Task<AiApprovalDecision> RequestAsync(
        AiApprovalRequest request,
        CancellationToken cancellationToken);
}

public sealed record AiApprovalRequest(
    string ToolName,
    string Summary,
    string? Diff,
    bool IsWrite);

public enum AiApprovalDecision
{
    Denied,
    Allowed,
    AllowedForSession,
}

/// <summary>UI 实现的当前脚本文档端口；AI 模块不直接接触编辑器控件。</summary>
public interface IScriptWorkspace
{
    DocumentSnapshot? Current { get; }

    string? DocumentId { get; }

    int Version { get; }

    string ContentHash { get; }

    event EventHandler? Changed;

    Task ApplyTextAsync(string text, CancellationToken cancellationToken);
}

/// <summary>内联编辑提案的落点；接受前重新校验文档版本与哈希。</summary>
public interface IAiEditApplier
{
    event EventHandler<AiEditProposal>? ProposalReady;

    AiEditProposal? Pending { get; }

    Task<AiEditApplyResult> AcceptAsync(
        AiEditProposal proposal,
        CancellationToken cancellationToken);

    void Reject(AiEditProposal proposal);
}

public sealed record AiEditApplyResult(bool Applied, string? ErrorCode = null, string? Message = null);
