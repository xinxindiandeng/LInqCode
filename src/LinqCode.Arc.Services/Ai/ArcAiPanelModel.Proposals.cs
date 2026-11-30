using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Ai;

// 内联修改提案：草案到达后待确认，接受时写回标签，拒绝时丢弃。
public sealed partial class ArcAiPanelModel : ObservableObject, IDisposable
{
    private void OnProposalReady(object? sender, AiEditProposal proposal)
    {
        _post(() =>
        {
            PendingProposal = new ArcAiProposal(proposal);
            StatusText = Loc("Ai.ProposalPending", "AI 准备修改当前脚本，确认后才会写入。");
        });
    }

    private async Task AcceptProposalAsync()
    {
        var pending = PendingProposal;
        if (pending is null || _editApplier is null)
        {
            return;
        }

        var result = await _editApplier.AcceptAsync(pending.Proposal, CancellationToken.None)
            .ConfigureAwait(true);
        StatusText = result.Applied
            ? Loc("Ai.Applied", "已把 AI 的修改写入当前标签。")
            : ArcLocalizationHub.Current?.Format("Ai.ApplyFailed", result.Message ?? string.Empty) ?? $"写入失败：{result.Message}";
        PendingProposal = null;
    }

    private void RejectProposal()
    {
        if (PendingProposal is { } pending)
        {
            _editApplier?.Reject(pending.Proposal);
        }

        PendingProposal = null;
        StatusText = Loc("Ai.Ignored", "已忽略 AI 的修改。");
    }
}
