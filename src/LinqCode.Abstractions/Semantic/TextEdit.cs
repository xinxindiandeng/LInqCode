namespace LinqCode.Abstractions.Semantic;

/// <summary>用户代码内的文本替换；Start/Length 基于 UTF-16 字符偏移。</summary>
public sealed record TextEdit(int Start, int Length, string NewText)
{
    public int End => Start + Length;

    public string ApplyTo(string text) =>
        string.Concat(text.AsSpan(0, Start), NewText, text.AsSpan(End));
}
