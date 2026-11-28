namespace LinqCode.Core.Instructions;

/// <summary>一条指令的说明；数据来自内置 JSON，界面只读。</summary>
public sealed record InstructionEntry
{
    public InstructionEntry(
        InstructionSet set,
        string mnemonic,
        string category,
        string summary,
        string description,
        string syntax,
        string example,
        string pseudocode,
        string? notes = null,
        IReadOnlyList<string>? aliases = null)
    {
        Set = set;
        Mnemonic = Require(mnemonic, nameof(mnemonic));
        Category = Require(category, nameof(category));
        Summary = Require(summary, nameof(summary));
        Description = Require(description, nameof(description));
        Syntax = Require(syntax, nameof(syntax));
        Example = Require(example, nameof(example));
        Pseudocode = Require(pseudocode, nameof(pseudocode));
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Aliases = aliases is { Count: > 0 } ? [.. aliases] : [];
        SearchText = string.Join(
            '\n',
            [Mnemonic, Category, Summary, Description, Syntax, Example, Notes ?? string.Empty, string.Join(' ', Aliases)]);
    }

    public InstructionSet Set { get; }

    /// <summary>界面上显示的指令集名字（IL / x64）。</summary>
    public string SetLabel => Set == InstructionSet.Il ? "IL" : "x64";

    public string Mnemonic { get; }

    public string Category { get; }

    /// <summary>一句话说明“是什么”。</summary>
    public string Summary { get; }

    /// <summary>较完整的语义、操作数栈变化或使用场景。</summary>
    public string Description { get; }

    /// <summary>写法/操作数形式。</summary>
    public string Syntax { get; }

    public string Example { get; }

    /// <summary>与示例等价的 C# 风格伪代码，帮助理解汇编在做什么。</summary>
    public string Pseudocode { get; }

    public string? Notes { get; }

    public IReadOnlyList<string> Aliases { get; }

    /// <summary>预拼接的检索文本，避免每次搜索重复拼接多个字段。</summary>
    internal string SearchText { get; }

    private static string Require(string value, string name) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException($"指令字段 {name} 不能为空", name)
            : value.Trim();
}
