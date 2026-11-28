using LinqCode.Abstractions.Semantic;

namespace LinqCode.UI.Editor;

/// <summary>
/// "鼠标底下是哪个词"的纯文本判断：按住 Ctrl 悬停时用它决定给哪一段加下划线。
/// </summary>
/// <remarks>
/// 【为什么不去问 Roslyn】这个判断发生在每一次鼠标移动里（每秒几十次）。为了知道"这个位置有没有符号"
/// 而建一次语义模型，成本远高于收益；而提示本身是**启发式**的——VS 也是在标识符上给下划线，
/// 真正"有没有定义"要等按下 Ctrl+点击时才由语义服务回答（没有就什么也不发生）。
/// <para>
/// 【为什么仍然值得抽成独立类型】边界条件比看上去多：鼠标停在词尾右侧一格、停在标点/空白上、
/// 停在 <c>@ident</c> 的 <c>@</c> 上、停在中文标识符上、偏移超出文本长度。这些都用单测钉住，
/// 否则表现是"有的词悬停有下划线、有的没有"，而这种不一致很难现场复现。
/// </para>
/// </remarks>
public static class WordSpan
{
    /// <summary>取 <paramref name="offset"/> 处的标识符区间；不在标识符上返回 <see cref="SourceRange.Empty"/>。</summary>
    /// <remarks>
    /// 【为什么只在空白处才向左退一格】鼠标停在词的最后一格与后面空白之间的空隙上时，
    /// <c>text[offset]</c> 已经是空格了，此时"视觉上还在词上"，退一格是对的。
    /// 但停在标点（<c>numbers.Count</c> 的 <c>.</c>）上就不该退——那会画出"鼠标明明在点上，
    /// 下划线却在左边那个词"的错觉。所以标点一律不命中。
    /// </remarks>
    public static SourceRange At(string text, int offset)
    {
        if (string.IsNullOrEmpty(text))
        {
            return SourceRange.Empty;
        }

        offset = Math.Clamp(offset, 0, text.Length);
        if (offset == text.Length || char.IsWhiteSpace(text[offset]))
        {
            if (offset == 0 || !IsIdentifierPart(text[offset - 1]))
            {
                return SourceRange.Empty;
            }

            offset--;
        }
        else if (!IsIdentifierPart(text[offset]))
        {
            return SourceRange.Empty;
        }

        var start = offset;
        while (start > 0 && IsIdentifierPart(text[start - 1]))
        {
            start--;
        }

        // 逐字标识符：@class 的 @ 属于这个词，否则下划线会从 class 才开始，看起来像半个词。
        if (start > 0 && text[start - 1] == '@')
        {
            start--;
        }

        var end = offset;
        while (end < text.Length && IsIdentifierPart(text[end]))
        {
            end++;
        }

        return end > start ? new SourceRange(start, end - start) : SourceRange.Empty;
    }

    /// <remarks>
    /// 只用 <see cref="char.IsLetterOrDigit(char)"/>：中文标识符（<c>数量</c>）也按"词"处理——
    /// C# 允许 Unicode 标识符，把它们排除在外会让中文变量名悬停时毫无反应。
    /// </remarks>
    private static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value == '_';
}
