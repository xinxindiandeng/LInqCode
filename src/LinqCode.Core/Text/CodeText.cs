using System.Globalization;

namespace LinqCode.Core.Text;

/// <summary>编译前的轻量代码文本判断：只做字符串扫描，不建语法树。</summary>
public static class CodeText
{
    private static readonly string[] MemberDeclarationKeywords =
    [
        "public",
        "private",
        "protected",
        "internal",
        "static",
        "sealed",
        "abstract",
        "partial",
        "readonly",
        "unsafe",
        "class",
        "struct",
        "interface",
        "enum",
        "record",
        "delegate",
        "namespace",
    ];

    /// <summary>代码里是否出现作为独立标识符的 <c>await</c>（注释与字符串中的同样算）。</summary>
    public static bool ContainsAwait(string? code) =>
        !string.IsNullOrEmpty(code) && ContainsWord(code, "await");

    /// <summary>是否有某一行以成员/类型声明的关键字开头。</summary>
    public static bool ContainsMemberDeclaration(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return false;
        }

        var remaining = code.AsSpan();
        while (!remaining.IsEmpty)
        {
            var newline = remaining.IndexOf('\n');
            var line = newline < 0 ? remaining : remaining[..newline];
            line = line.Trim();

            foreach (var keyword in MemberDeclarationKeywords)
            {
                if (line.StartsWith(keyword, StringComparison.Ordinal)
                    && (line.Length == keyword.Length || !IsIdentifierPart(line[keyword.Length])))
                {
                    return true;
                }
            }

            if (newline < 0)
            {
                break;
            }

            remaining = remaining[(newline + 1)..];
        }

        return false;
    }

    private static bool ContainsWord(string text, string word)
    {
        var start = 0;
        while (start <= text.Length - word.Length)
        {
            var index = text.IndexOf(word, start, StringComparison.Ordinal);
            if (index < 0)
            {
                return false;
            }

            if ((index == 0 || !IsIdentifierPart(text[index - 1]))
                && (index + word.Length == text.Length || !IsIdentifierPart(text[index + word.Length])))
            {
                return true;
            }

            start = index + 1;
        }

        return false;
    }

    private static bool IsIdentifierPart(char value) =>
        char.IsLetterOrDigit(value)
        || value == '_'
        || char.GetUnicodeCategory(value) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.ConnectorPunctuation;
}
