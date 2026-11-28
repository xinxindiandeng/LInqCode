using LinqCode.Abstractions.Snippets;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>片段展开的缩进与光标/选区落点——写错了肉眼很难发现，所以锁成断言。</summary>
public sealed class SnippetTextTests
{
    [Fact]
    public void InsertReindentsFollowingLinesAndMovesCaret()
    {
        var snippet = new CodeSnippet("each", "遍历集合", "foreach (var item in items)\n{\n    \u2038\n}");

        var result = SnippetText.Expand(snippet, "    ");

        Assert.Equal("foreach (var item in items)\n    {\n        \n    }", result.Text);
        Assert.Equal(result.Text.IndexOf("\n        \n", StringComparison.Ordinal) + 9, result.CaretOffset);
        Assert.Equal(0, result.SelectionLength);
    }

    [Fact]
    public void SurroundIndentsSelectionToMarkerColumn()
    {
        var snippet = new CodeSnippet("if", "if 语句", "if (condition)\n{\n    \u2037\n}", IsSurround: true);

        var result = SnippetText.Expand(snippet, "  ", "a();\nb();");

        Assert.Equal("if (condition)\n  {\n      a();\n      b();\n  }", result.Text);
        Assert.Equal("a();\n      b();", result.Text.Substring(result.SelectionStart, result.SelectionLength));
    }
}
