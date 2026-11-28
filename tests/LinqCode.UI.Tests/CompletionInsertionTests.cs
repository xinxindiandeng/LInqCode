using LinqCode.UI.Editor;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>补全插入的文本规则（纯函数部分）与"注释/字符串内不弹窗"的扫描器。</summary>
public sealed class CompletionInsertionTests
{
    [Fact]
    public void MethodKeepsCaretInsideParentheses()
    {
        var result = CompletionInsertion.Prepare("ToUpper()", 8, null, string.Empty);

        Assert.Equal("ToUpper()", result.Text);
        Assert.Equal(8, result.CaretOffset);
    }

    [Fact]
    public void SkipsParenthesesWhenCallAlreadyFollows()
    {
        var result = CompletionInsertion.Prepare("ToUpper()", 8, '(', string.Empty);

        Assert.Equal("ToUpper", result.Text);
        Assert.Equal(7, result.CaretOffset);
    }

    [Fact]
    public void MultiLineSnippetFollowsCurrentIndent()
    {
        const string template = "try\n{\n    \n}\ncatch (Exception ex)\n{\n    \n}";

        // 插入符落在模板第 3 行四个空格之后（片段模板里 ‸ 的常见位置）。
        var result = CompletionInsertion.Prepare(template, 10, null, "        ");

        Assert.StartsWith("try\n        {", result.Text, StringComparison.Ordinal);
        Assert.Contains("\n        catch", result.Text, StringComparison.Ordinal);

        // 前两行的缩进各插了 8 个空格，插入符跟着右移 16。
        Assert.Equal(10 + 16, result.CaretOffset);
    }

    [Fact]
    public void MultiLineSnippetAtColumnZeroStaysFlush()
    {
        const string template = "if (condition)\n{\n    \n}";

        var result = CompletionInsertion.Prepare(template, 16, null, string.Empty);

        Assert.Equal(template, result.Text);
        Assert.Equal(16, result.CaretOffset);
    }

    [Fact]
    public void NegativeCaretFallsToEnd()
    {
        var result = CompletionInsertion.Prepare("WriteLine", -1, null, string.Empty);

        Assert.Equal("WriteLine".Length, result.CaretOffset);
    }

    [Theory]
    [InlineData("// 这是一段注释 Conso", true)]
    [InlineData("var text = \"Conso", true)]
    [InlineData("var text = \"abc\"; Cons", false)]
    [InlineData("/* 块注释\n第二行 Conso", true)]
    [InlineData("var ch = 'x'; Cons", false)]
    [InlineData("var path = @\"C:\\temp\\Conso", true)]
    [InlineData("var s = $\"{value} Cons", true)]
    // 孔洞里是代码：`$"{Conso` 停在孔洞内，允许补全；补上 "}" 就回到字符串正文。
    [InlineData("var s = $\"{Conso", false)]
    [InlineData("var s = $\"{Conso}", true)]
    [InlineData("var s = $\"{{literal}} Conso", true)]
    [InlineData("Console.WriteLine(\"a\"); Conso", false)]
    public void ScannerDetectsCommentsAndStrings(string code, bool expected) =>
        Assert.Equal(expected, CodeContextScanner.IsInCommentOrString(code, code.Length));

    [Fact]
    public void ScannerHandlesVerbatimEscapedQuotes()
    {
        const string code = "var s = @\"he said \"\"hi\"\" and Conso";

        Assert.True(CodeContextScanner.IsInCommentOrString(code, code.Length));
    }

    [Fact]
    public void ScannerHandlesRawStringLiteral()
    {
        const string code = "var s = \"\"\"\nraw Conso";

        Assert.True(CodeContextScanner.IsInCommentOrString(code, code.Length));
    }
}
