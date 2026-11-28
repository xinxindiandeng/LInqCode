using LinqCode.Core.Queries;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 执行选中的语义契约：换正文、沿用文件头、Program 降级、原文档不受影响。
/// 两个前端都走 <see cref="QueryDocument.ForSelection"/>，这里钉死它就不会出现两端行为分叉。
/// </summary>
public sealed class QuerySelectionTests
{
    [Fact]
    public void ProgramSelectionIsDowngradedToStatements()
    {
        var document = QueryDocument.Parse(
            "<Query Kind=\"Program\">\n  <NuGetReference>Newtonsoft.Json,13.0.3</NuGetReference>\n</Query>\n\nstatic void Main() { }");
        var derived = document.ForSelection("var x = 1;\nx.Dump();");

        Assert.Equal(QueryKind.Statements, QueryKindDetector.Detect(derived));
        Assert.Equal("var x = 1;\nx.Dump();", derived.Code);
        // 头部（含 NuGet 引用）必须跟着走，否则选中执行会丢引用。
        var reference = Assert.Single(derived.Header.NuGetReferences);
        Assert.Equal("Newtonsoft.Json", reference.Id);
    }

    [Fact]
    public void SelectionDoesNotMutateOriginalDocument()
    {
        var document = QueryDocument.Parse("<Query Kind=\"Program\">\n</Query>\n\nstatic void Main() { }");
        _ = document.ForSelection("var x = 1;");

        // 原始文档必须还是 Program，且正文没被替换——否则用户脚本会被"执行选中"悄悄改掉。
        Assert.Equal(QueryKind.Program, document.Header.Kind);
        Assert.Contains("Main", document.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpressionSelectionStaysExpression()
    {
        var document = QueryDocument.Parse("<Query Kind=\"Expression\">\n</Query>\n\n1 + 1");
        var derived = document.ForSelection("2 + 2");

        Assert.Equal(QueryKind.Expression, QueryKindDetector.Detect(derived));
        Assert.Equal("2 + 2", derived.Code);
    }

    [Fact]
    public void SelectionWithoutExplicitKindIsDetectedFromTheSelection()
    {
        // 没有头部时按选中文本自身推断：语句块不该被判成表达式。
        var document = QueryDocument.Parse("var a = 1;");
        var derived = document.ForSelection("foreach (var x in xs) { x.Dump(); }");

        Assert.Equal(QueryKind.Statements, QueryKindDetector.Detect(derived));
    }

    [Fact]
    public void SqlSelectionKeepsSelectStatement()
    {
        var document = QueryDocument.Parse("<Query Kind=\"SQL\">\n</Query>\n\nSELECT 1");
        var derived = document.ForSelection("SELECT * FROM Orders");

        Assert.Equal(QueryKind.Sql, QueryKindDetector.Detect(derived));
    }
}
