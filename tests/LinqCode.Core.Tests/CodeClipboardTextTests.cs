using LinqCode.Core.Queries;
using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>「复制为 Markdown」的围栏规则：换行归一、语言标签、正文自带反引号时围栏变长。</summary>
public sealed class CodeClipboardTextTests
{
    [Fact]
    public void WrapsSelectionIntoCsharpFence() =>
        Assert.Equal("```csharp\nvar x = 1;\n```", CodeClipboardText.MarkdownCodeBlock("var x = 1;", "csharp"));

    [Fact]
    public void FenceGrowsWhenBodyContainsTripleBackticks()
    {
        var markdown = CodeClipboardText.MarkdownCodeBlock("a\n```\nb", "sql");

        Assert.StartsWith("````sql\n", markdown, StringComparison.Ordinal);
        Assert.EndsWith("\n````", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowsNewLinesAreNormalized()
    {
        var markdown = CodeClipboardText.MarkdownCodeBlock("a\r\nb\r\n", "csharp");

        Assert.Equal("```csharp\na\nb\n```", markdown);
    }

    [Fact]
    public void BlankSelectionProducesEmptyString() =>
        Assert.Equal(string.Empty, CodeClipboardText.MarkdownCodeBlock("  \n", "csharp"));

    [Theory]
    [InlineData(QueryKind.Sql, "sql")]
    [InlineData(QueryKind.Statements, "csharp")]
    [InlineData(QueryKind.Program, "csharp")]
    public void QueryKindMapsToFenceTag(QueryKind kind, string expected) =>
        Assert.Equal(expected, CodeClipboardText.LanguageTag(kind));

    [Fact]
    public void StringLiteralQuotesAndEscapesEveryBackslashAndQuote() =>
        Assert.Equal("\"a\\\\b\\\"c\"", CodeClipboardText.StringLiteral("a\\b\"c"));

    [Fact]
    public void StringLiteralNormalizesEveryNewLineToASingleEscape()
    {
        Assert.Equal("\"a\\nb\\nc\"", CodeClipboardText.StringLiteral("a\r\nb\rc"));
        Assert.Equal("\"tab\\there\"", CodeClipboardText.StringLiteral("tab\there"));
    }

    [Fact]
    public void StringLiteralUsesUnicodeEscapeForRemainingControlCharacters() =>
        Assert.Equal("\"\\u0001\"", CodeClipboardText.StringLiteral("\u0001"));

    [Fact]
    public void StringLiteralKeepsUnicodeAsIsAndWrapsEmptyInput()
    {
        Assert.Equal("\"中文🙂\"", CodeClipboardText.StringLiteral("中文🙂"));
        Assert.Equal("\"\"", CodeClipboardText.StringLiteral(string.Empty));
    }
}
