using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.Results;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Output;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 输出面板：页签、结果集选择器、纯表格/混合输出两条路径、表达式与 SQL 页的提示。
/// </summary>
/// <remarks>
/// 面板是「文档结果的视图」，所以这里让文档真的跑一次（用桩会话喂结果块），
/// 再看面板的派生状态对不对——绕开编排只测面板的话，最容易漏的正是「结果换了面板没跟着换」。
/// </remarks>
public sealed class OutputPanelTests
{
    [Fact]
    public void SevenTabsWithResultsSelected()
    {
        var panel = Create().Output;

        Assert.Equal(
            new[]
            {
                OutputTab.Results,
                OutputTab.Expression,
                OutputTab.Sql,
                OutputTab.Inspection,
                OutputTab.Syntax,
                OutputTab.Debug,
                OutputTab.Ai,
            },
            panel.Tabs.Select(item => item.Tab).ToArray());
        Assert.True(panel.Tabs[0].IsSelected);
        Assert.True(panel.IsResultsTab);
        Assert.Equal("结果", panel.Tabs[0].Title);
        Assert.Equal("结果", panel.SelectedTabTitle);
    }

    [Fact]
    public void EmptyPanelSaysPressF5()
    {
        var document = Create();

        // 没有结果、也没在跑：显示引导语而不是空白页。
        Assert.True(document.Output.IsEmpty);
        Assert.False(document.Output.IsGridOnly);
        Assert.Empty(document.Output.ResultSets);
        Assert.Equal("0 行", document.Output.Pager.RowsText);
    }

    [Fact]
    public async Task GridOnlyRunFeedsTheNativeTable()
    {
        var document = Create(sink => sink.WriteAsync(
            QueryDoubles.Chunk(ResultPayloadKind.Grid, grid: new GridPayload(["A", "B"], [["1", "2"], ["3", "4"]], 2)),
            CancellationToken.None));

        await document.RunAsync();

        var panel = document.Output;
        Assert.True(panel.IsGridOnly);
        Assert.False(panel.IsEmpty);
        var set = Assert.Single(panel.ResultSets);
        Assert.Same(set, panel.SelectedResultSet);
        Assert.Equal(2, panel.Pager.TotalRows);
        Assert.Equal("2 行", panel.Pager.RowsText);
        // 表头来自结果本身，界面据此建列。
        Assert.Equal(new[] { "A", "B" }, panel.Pager.Source!.Columns.Select(column => column.Header).ToArray());
    }

    [Fact]
    public async Task MixedResultsFallBackToTheBlockList()
    {
        var document = Create(async sink =>
        {
            await sink.WriteAsync(
                QueryDoubles.Chunk(ResultPayloadKind.Grid, grid: new GridPayload(["A"], [["1"]], 1)),
                CancellationToken.None);
            await sink.WriteAsync(QueryDoubles.Chunk(ResultPayloadKind.Text), CancellationToken.None);
        });

        await document.RunAsync();

        // 一次 Dump 又有表又有标量：表格控件只装得下一张表，走块列表两种都看得见。
        Assert.False(document.Output.IsGridOnly);
        Assert.Single(document.Output.ResultSets);
        Assert.Equal(2, document.Results.Count);
    }

    [Fact]
    public async Task TwoGridsGetAChooserAndSelectionSurvivesARerun()
    {
        GridPayload[] payloads =
        [
            new(["A"], [["1"]], 1),
            new(["B"], [["2"]], 1),
        ];
        var document = Create(async sink =>
        {
            foreach (var payload in payloads)
            {
                await sink.WriteAsync(QueryDoubles.Chunk(ResultPayloadKind.Grid, grid: payload), CancellationToken.None);
            }
        });

        await document.RunAsync();
        var panel = document.Output;
        Assert.Equal(2, panel.ResultSets.Count);

        panel.SelectedResultSet = panel.ResultSets[1];
        Assert.Equal("B", panel.Pager.Source!.Columns[0].Header);

        // 连续 F5：用户在看第二张，刷新后还该停在第二张。
        // 两张表可能同名（都叫「Dump」），所以按位置认，位置不成立再按标题找。
        await document.RunAsync();
        Assert.Equal("B", panel.SelectedResultSet!.Grid.Columns[0].Header);
        Assert.Equal("B", panel.Pager.Source!.Columns[0].Header);
    }

    [Fact]
    public async Task SelectingAnotherGridReloadsThePager()
    {
        GridPayload[] payloads =
        [
            new(["A"], [["1"], ["2"]], 2),
            new(["B"], [["9"]], 1),
        ];
        var document = Create(async sink =>
        {
            foreach (var payload in payloads)
            {
                await sink.WriteAsync(QueryDoubles.Chunk(ResultPayloadKind.Grid, grid: payload), CancellationToken.None);
            }
        });

        await document.RunAsync();
        var panel = document.Output;

        panel.SelectedResultSet = panel.ResultSets[1];

        Assert.Equal(1, panel.Pager.TotalRows);
        Assert.Equal("1 行", panel.Pager.RowsText);
    }

    [Fact]
    public async Task SqlTabShowsTheQueryTextForSqlQueries()
    {
        var document = Create();
        document.Code = "SELECT * FROM Orders";

        await document.Output.SelectTabAsync(OutputTab.Sql);

        Assert.True(document.Output.IsSqlTab);
        Assert.Equal("SELECT * FROM Orders", document.Output.SqlText);
        Assert.True(document.Output.HasSqlText);
        Assert.Equal(string.Empty, document.Output.SqlHint);
    }

    [Fact]
    public async Task SqlTabExplainsWhenNothingWasTranslated()
    {
        var document = Create();

        await document.Output.SelectTabAsync(OutputTab.Sql);

        // 纯内存里的 C# 查询不会下发 SQL：空白页什么都不说最让人困惑（文案与 WPF 版同键）。
        Assert.False(document.Output.HasSqlText);
        Assert.Contains("未使用 SQL", document.Output.SqlHint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpressionTabExplainsStatementsMode()
    {
        var document = Create(inspection: new FakeInspectionService { Expression = "InvocationExpression" });

        await document.Output.SelectTabAsync(OutputTab.Expression);

        // 语句模式没有「一个表达式」可言，硬算只会得到一棵包着整段代码的树。
        Assert.False(document.Output.HasExpressionText);
        Assert.Contains("C# Expression", document.Output.ExpressionHint, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpressionTabShowsTheTreeForExpressionQueries()
    {
        var document = Create(inspection: new FakeInspectionService { Expression = "InvocationExpression\n  MemberAccess" });
        document.Code = "Enumerable.Range(1, 5).Sum()";
        document.Language = "C# Expression";

        await document.Output.SelectTabAsync(OutputTab.Expression);

        Assert.True(document.Output.HasExpressionText);
        Assert.Contains("InvocationExpression", document.Output.ExpressionText, StringComparison.Ordinal);
        Assert.Equal(string.Empty, document.Output.ExpressionHint);
    }

    [Fact]
    public async Task InspectionTabWithoutAssemblySaysSo()
    {
        var document = Create(inspection: new FakeInspectionService());

        await document.Output.SelectTabAsync(OutputTab.Inspection);

        // 没跑过就没有编译产物：显示与 WPF 版一致的空态文案（Results.Inspection.Empty）。
        Assert.True(document.Output.Inspection.IsEmpty);
        Assert.Contains("运行查询后", document.Output.Inspection.EmptyHint, StringComparison.Ordinal);
    }

    [Fact]
    public void TogglingCollapseKeepsTheSelectedTab()
    {
        var panel = Create().Output;

        panel.IsCollapsed = true;

        Assert.True(panel.IsCollapsed);
        Assert.True(panel.IsResultsTab);
    }

    [Fact]
    public async Task TabTitlesAreSelectableAndMutuallyExclusive()
    {
        var panel = Create().Output;

        await panel.SelectTabAsync(OutputTab.Syntax);

        Assert.True(panel.IsSyntaxTab);
        Assert.False(panel.IsResultsTab);
        Assert.Equal("语法", panel.SelectedTabTitle);
        Assert.Single(panel.Tabs, item => item.IsSelected);
    }

    private static ArcDocument Create(
        Func<IResultSink, Task>? execute = null,
        IQueryInspectionService? inspection = null) =>
        new(
            new StubCompiler(QueryDoubles.Success("ok")),
            new StubSessionFactory(execute ?? (_ => Task.CompletedTask)),
            QueryDoubles.Options,
            // 测试里没有消息循环，回写直接在当前线程执行。
            post: action => action(),
            inspection: inspection);
}
