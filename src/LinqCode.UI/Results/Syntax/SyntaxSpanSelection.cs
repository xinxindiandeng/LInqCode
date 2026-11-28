namespace LinqCode.UI.Results;

/// <summary>Syntax 面板选中的源码区间；<see cref="Length"/> 为 0 表示"没有选中"（用于清除编辑器高亮）。</summary>
public sealed record SyntaxSpanSelection(int Start, int Length, string Kind)
{
    public static SyntaxSpanSelection None { get; } = new(0, 0, string.Empty);

    public bool IsEmpty => Length <= 0;
}
