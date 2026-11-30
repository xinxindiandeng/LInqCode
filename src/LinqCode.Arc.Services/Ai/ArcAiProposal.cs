using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Localization;

namespace LinqCode.Arc.Services.Ai;

/// <summary>面板中的一个待确认修改；接受时才把全文写回标签。</summary>
public sealed class ArcAiProposal
{
    public ArcAiProposal(AiEditProposal proposal)
    {
        Proposal = proposal;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public AiEditProposal Proposal { get; }

    public string Summary => ArcLocalizationHub.Current?.Format("Ai.ProposalSummary", Proposal.DocumentId, Proposal.Hunks.Count)
        ?? $"AI 想修改 {Proposal.DocumentId}（{Proposal.Hunks.Count} 处）";
}
