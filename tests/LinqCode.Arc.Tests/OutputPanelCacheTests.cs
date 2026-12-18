using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Output;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 输出面板派生视图的缓存与重试：解析不便宜不能每次都算，但失败/取消也不能被缓存成永不重试。
/// </summary>
public sealed class OutputPanelCacheTests
{
    [Fact]
    public async Task ExpressionTabRetriesAfterTransientFailureAndCachesSuccess()
    {
        var inspection = new FakeInspectionService
        {
            Expression = "InvocationExpression",
            DumpExpressionError = new InvalidOperationException("first attempt failed"),
        };
        var document = Create(inspection);
        document.Code = "Enumerable.Range(1, 5).Sum()";
        document.Language = "C# Expression";

        await document.Output.SelectTabAsync(OutputTab.Expression);

        Assert.False(document.Output.HasExpressionText);
        Assert.Contains("first attempt failed", document.Output.ExpressionHint, StringComparison.Ordinal);

        // 旧实现把缓存键写在对齐 await 之前：失败后同一段代码再切回来直接 return，永远停在失败提示上。
        inspection.DumpExpressionError = null;
        await document.Output.SelectTabAsync(OutputTab.Expression);

        Assert.True(document.Output.HasExpressionText);
        Assert.Equal(string.Empty, document.Output.ExpressionHint);
        Assert.Equal(2, inspection.DumpExpressionCalls);

        // 成功之后才缓存：再切回表达式页不重复解析。
        await document.Output.SelectTabAsync(OutputTab.Results);
        await document.Output.SelectTabAsync(OutputTab.Expression);
        Assert.Equal(2, inspection.DumpExpressionCalls);
    }

    [Fact]
    public async Task ExpressionTabRetriesAfterCancellation()
    {
        var inspection = new FakeInspectionService { Expression = "InvocationExpression" };
        var document = Create(inspection);
        document.Code = "Enumerable.Range(1, 5).Sum()";
        document.Language = "C# Expression";
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await document.Output.SelectTabAsync(OutputTab.Expression, cancellation.Token);
        Assert.False(document.Output.HasExpressionText);
        Assert.Contains("取消", document.Output.ExpressionHint, StringComparison.Ordinal);

        await document.Output.SelectTabAsync(OutputTab.Expression);

        Assert.True(document.Output.HasExpressionText);
        Assert.Equal(string.Empty, document.Output.ExpressionHint);
    }

    [Fact]
    public async Task SyntaxTabDoesNotReparseUnchangedCodeButReloadsAfterEdits()
    {
        var inspection = new FakeInspectionService { Snapshot = FakeInspectionService.SmallTree() };
        var document = Create(inspection);
        document.Code = "var x = a + b;";

        await document.Output.SelectTabAsync(OutputTab.Syntax);
        await document.Output.SelectTabAsync(OutputTab.Results);
        await document.Output.SelectTabAsync(OutputTab.Syntax);

        Assert.Equal(1, inspection.BuildSyntaxTreeCalls);
        Assert.True(document.Output.Syntax.TotalRows > 0);

        document.Code = "var y = c + d;";
        await document.Output.SelectTabAsync(OutputTab.Syntax);

        Assert.Equal(2, inspection.BuildSyntaxTreeCalls);
        Assert.True(document.Output.Syntax.TotalRows > 0);
    }

    [Fact]
    public async Task SyntaxTabRetriesAfterFailure()
    {
        var inspection = new FakeInspectionService
        {
            Snapshot = FakeInspectionService.SmallTree(),
            BuildSyntaxTreeError = new InvalidOperationException("roslyn broke"),
        };
        var document = Create(inspection);
        document.Code = "var x = a + b;";

        await document.Output.SelectTabAsync(OutputTab.Syntax);
        Assert.Contains("roslyn broke", document.Output.Syntax.Hint, StringComparison.Ordinal);

        inspection.BuildSyntaxTreeError = null;
        await document.Output.SelectTabAsync(OutputTab.Syntax);

        Assert.Equal(2, inspection.BuildSyntaxTreeCalls);
        Assert.True(document.Output.Syntax.TotalRows > 0);
    }

    private static ArcDocument Create(FakeInspectionService inspection) =>
        new(
            new StubCompiler(QueryDoubles.Success("ok")),
            new StubSessionFactory(_ => Task.CompletedTask),
            QueryDoubles.Options,
            post: action => action(),
            inspection: inspection);
}
