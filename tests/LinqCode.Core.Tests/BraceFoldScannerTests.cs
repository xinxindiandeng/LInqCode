using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>花括号折叠扫描：嵌套层级、跨行过滤、字符串/注释中的括号忽略、多余右括号报错位置。</summary>
public sealed class BraceFoldScannerTests
{
    [Fact]
    public void FindsNestedFoldsSortedByStart()
    {
        const string code = "class C\n{\n    void M()\n    {\n    }\n}\n";

        var (folds, error) = BraceFoldScanner.Scan(code);

        Assert.Equal(-1, error);
        Assert.Equal(2, folds.Count);
        Assert.Equal(code.IndexOf('{'), folds[0].Start);
        Assert.Equal(code.LastIndexOf('}') + 1, folds[0].End);
        Assert.Equal(code.IndexOf("{\n    }", StringComparison.Ordinal), folds[1].Start);
    }

    [Fact]
    public void SameLineBracesProduceNoFold()
    {
        var (folds, _) = BraceFoldScanner.Scan("var x = new[] { 1, 2 };");

        Assert.Empty(folds);
    }

    [Fact]
    public void IgnoresBracesInsideStringsAndComments()
    {
        const string code = "var s = \"{\";\n// }\n/* { } */\nvar c = '{';\n";

        var (folds, error) = BraceFoldScanner.Scan(code);

        Assert.Empty(folds);
        Assert.Equal(-1, error);
    }

    [Fact]
    public void ReportsFirstUnmatchedClosingBrace()
    {
        var (folds, error) = BraceFoldScanner.Scan("}\nvar x = 1;\n}");

        Assert.Empty(folds);
        Assert.Equal(0, error);
    }
}
