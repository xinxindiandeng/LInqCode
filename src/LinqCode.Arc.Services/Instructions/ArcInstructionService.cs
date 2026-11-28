using LinqCode.Arc.Localization;
using LinqCode.Core.Instructions;

namespace LinqCode.Arc.Services.Instructions;

/// <summary>界面只读的指令条目；不把 LinqCode.Core 的模型直接暴露给 Avalonia。</summary>
public sealed record ArcInstruction(
    string SetLabel,
    string Mnemonic,
    string Category,
    string Summary,
    string Description,
    string Syntax,
    string Example,
    string Pseudocode,
    string? Notes,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<ArcInstructionLine> Walkthrough);

public sealed record ArcInstructionLine(string Code, string Explanation);

/// <summary>指令助手的数据门面：检索 IL / x64 指令并给出逐行讲解。</summary>
public sealed class ArcInstructionService
{
    private readonly InstructionCatalog _catalog;

    public ArcInstructionService(InstructionCatalog? catalog = null)
    {
        _catalog = catalog ?? InstructionCatalog.Default;
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    /// <summary>筛选下拉的显示项；第一项是「全部」。</summary>
    public IReadOnlyList<string> SetFilters { get; } = [Loc("Instruction.Filter.All", "全部"), "IL", "x64"];

    public IReadOnlyList<ArcInstruction> Search(string? query, string? setFilter)
    {
        var set = setFilter switch
        {
            "IL" => InstructionSet.Il,
            "x64" => InstructionSet.X64,
            _ => (InstructionSet?)null,
        };

        return _catalog.Search(query, set).Select(ToView).ToArray();
    }

    private ArcInstruction ToView(InstructionEntry entry) =>
        new(
            entry.SetLabel,
            entry.Mnemonic,
            entry.Category,
            entry.Summary,
            entry.Description,
            entry.Syntax,
            entry.Example,
            entry.Pseudocode,
            entry.Notes,
            entry.Aliases,
            _catalog.ExplainExample(entry)
                .Select(line => new ArcInstructionLine(line.Code, line.Explanation))
                .ToArray());
}
