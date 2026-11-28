using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>括号配对：正向/反向查找、字符串与注释里的括号忽略、不配对时返回 -1。</summary>
public sealed class BracketMatcherTests
{
    [Fact]
    public void FindsMatchInBothDirections()
    {
        const string code = "void M(int a) { var x = (1 + 2); }";
        var open = code.IndexOf('(');
        var close = code.IndexOf(')');

        Assert.Equal(close, BracketMatcher.FindMatch(code, open));
        // 光标停在右括号后面时按光标前一个字符查找。
        Assert.Equal(open, BracketMatcher.FindMatch(code, close + 1));
    }

    [Fact]
    public void NestedBracketsMatchTheirLevel()
    {
        const string code = "var x = F(A(1), B(2));";
        var outerOpen = code.IndexOf('(');
        var outerClose = code.LastIndexOf(')');

        Assert.Equal(outerClose, BracketMatcher.FindMatch(code, outerOpen));
        Assert.Equal(outerOpen, BracketMatcher.FindMatch(code, outerClose));
    }

    [Fact]
    public void IgnoresBracketsInsideStringsAndComments()
    {
        const string code = "var s = \"(\"; // )\n/* [ */ var x = 1;\nvar c = '[';";

        Assert.Equal(-1, BracketMatcher.FindMatch(code, code.IndexOf('"') + 1));
        Assert.Equal(-1, BracketMatcher.FindMatch(code, code.IndexOf("//", StringComparison.Ordinal) + 3));
        Assert.Equal(-1, BracketMatcher.FindMatch(code, code.IndexOf("/*", StringComparison.Ordinal) + 3));
        Assert.Equal(-1, BracketMatcher.FindMatch(code, code.IndexOf('\'')));
    }

    [Fact]
    public void ReturnsMinusOneWhenNoBracketOrMismatch()
    {
        Assert.Equal(-1, BracketMatcher.FindMatch("var x = 1;", 5));
        Assert.Equal(-1, BracketMatcher.FindMatch("(]", 0));
        Assert.Equal(-1, BracketMatcher.FindMatch(string.Empty, 0));
    }
}
