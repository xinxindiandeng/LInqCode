using LINQPad;
using LinqCode.Runtime.Inspection;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class SyntaxTreeDumpTests
{
    private readonly QueryInspectionService _service = new();

    [Fact]
    public void SyntaxDumpUsesTreeGuidesAndKinds()
    {
        var text = _service.DumpSyntax("var x = 1 + 2;");

        Assert.Contains("CompilationUnit", text, StringComparison.Ordinal);
        Assert.Contains("├─ ", text, StringComparison.Ordinal);
        Assert.Contains("NumericLiteralExpression", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpressionDumpStartsAtTheExpression()
    {
        var text = _service.DumpExpression("1 + 1");

        Assert.Contains("AddExpression", text, StringComparison.Ordinal);
        Assert.DoesNotContain("CompilationUnit", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TokenTextKeepsLineBreaksEscapedOnOneLine()
    {
        // 逐字字符串字面量可以跨行，用来验证换行在输出里被转义而不是拆行。
        var text = _service.DumpSyntax("var s = @\"a\nb\";");

        Assert.Contains("StringLiteralToken", text, StringComparison.Ordinal);
        Assert.Contains("\\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\nb\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SyntaxTreeSnapshotStartsWithCompilationUnit()
    {
        var snapshot = _service.BuildSyntaxTree("var x = 1 + 2;");

        Assert.False(snapshot.IsEmpty);
        var root = snapshot.Rows[0];
        Assert.Equal("CompilationUnit", root.Kind);
        Assert.Equal(-1, root.ParentIndex);
        Assert.Equal(0, root.Depth);
        Assert.Equal(string.Empty, root.Text);
        Assert.False(root.IsToken);
        Assert.False(root.IsTrivia);
        Assert.True(root.HasChildren);
    }

    [Fact]
    public void SyntaxTreeSnapshotMapsTokenSpansToSource()
    {
        const string code = "var x = 1 + 2;";
        var snapshot = _service.BuildSyntaxTree(code);

        var literal = Assert.Single(snapshot.Rows, row => row.Kind == "NumericLiteralToken" && row.Text == "1");
        Assert.True(literal.IsToken);
        Assert.Equal(code.IndexOf('1'), literal.Start);
        Assert.Equal(1, literal.Length);
        Assert.Equal(literal.Start + literal.Length, literal.End);
        Assert.True(literal.Depth > 0);
    }

    [Fact]
    public void SyntaxTreeSnapshotAttachesTriviaToOwningToken()
    {
        var snapshot = _service.BuildSyntaxTree("var x = 1;\nvar y = 2;");
        var trivia = snapshot.Rows.Where(row => row.IsTrivia).ToArray();

        Assert.NotEmpty(trivia);
        Assert.All(trivia, row =>
        {
            Assert.True(row.ParentIndex >= 0);
            Assert.Contains(row.PropertyName, new[] { "Lead", "Trail" });
        });
        Assert.All(trivia, row => Assert.True(snapshot.Rows[row.ParentIndex].IsToken));
    }

    [Fact]
    public void SyntaxTreeSnapshotKeepsPreorderParentIndexes()
    {
        var snapshot = _service.BuildSyntaxTree("void Hello() => Console.WriteLine(\"Hi\");");

        for (var index = 1; index < snapshot.Rows.Count; index++)
        {
            var row = snapshot.Rows[index];
            Assert.Equal(index, row.Index);
            Assert.InRange(row.ParentIndex, 0, index - 1);
            Assert.Equal(snapshot.Rows[row.ParentIndex].Depth + 1, row.Depth);
        }
    }

    [Fact]
    public void SyntaxTreeSnapshotEscapesLineBreaksInsideTokenText()
    {
        var snapshot = _service.BuildSyntaxTree("var s = @\"a\nb\";");
        var literal = Assert.Single(snapshot.Rows, row => row.Kind == "StringLiteralToken");

        Assert.Contains("\\n", literal.Text, StringComparison.Ordinal);
        Assert.False(literal.Text.Contains('\n'));
    }

    [Fact]
    public void SyntaxTreeSnapshotTruncatesLargeSource()
    {
        var code = string.Join(
            '\n',
            Enumerable.Range(0, 3000).Select(index => $"var v{index} = {index};"));

        var snapshot = _service.BuildSyntaxTree(code);

        Assert.True(snapshot.Truncated);
        Assert.Equal(4000, snapshot.Rows.Count);
    }
}
