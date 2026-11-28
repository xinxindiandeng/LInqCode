namespace LinqCode.Abstractions.Semantic;

/// <summary>补全项。ReplacementStart/Length 指向用户代码中应被替换的前缀。</summary>
public sealed record CompletionItem(
    string DisplayText,
    string InsertText,
    string Kind,
    string? Detail = null,
    string? Documentation = null,
    int ReplacementStart = 0,
    int ReplacementLength = 0,
    string? SortText = null)
{
    /// <summary>同名成员（重载）个数；大于 1 时界面显示 <c>(n 个重载)</c>。</summary>
    public int OverloadCount { get; init; } = 1;

    /// <summary>右侧提示：方法的返回类型，或成员的声明类型；为空则不显示。</summary>
    public string? TypeHint { get; init; }

    /// <summary>插入后插入符相对 <see cref="InsertText"/> 起点的偏移；-1 表示放到末尾。</summary>
    public int CaretOffset { get; init; } = -1;

    /// <summary>候选来源，界面据此决定图标与配色：<c>Symbol</c> / <c>Keyword</c> / <c>Snippet</c>。</summary>
    public string Source { get; init; } = "Symbol";

    /// <summary>匹配质量，越小越靠前（0 = 前缀精确命中）。仅用于同一 <see cref="SortText"/> 内部排序。</summary>
    public int Rank { get; init; }
}
