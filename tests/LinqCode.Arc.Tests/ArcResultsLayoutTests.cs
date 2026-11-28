using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Output;
using LinqCode.Core.Layout;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 结果区分屏与全屏：布局状态挂在文档上、副面板按需创建、通知同时落到两块。
/// </summary>
/// <remarks>
/// 这一组只验服务层：界面把枚举翻成行列的那一半要靠离屏截图（<c>--shot</c>）看，
/// 因为「两栏有没有真的并排」是像素事实，不是对象状态。
/// </remarks>
public sealed class ArcResultsLayoutTests
{
    [Fact]
    public void SecondaryPaneDoesNotExistBeforeSplit()
    {
        var document = Create();

        Assert.Equal(ResultsPaneLayout.Single, document.ResultsLayout);
        Assert.False(document.IsResultsSplit);
        Assert.Null(document.SecondaryOutput);
    }

    [Fact]
    public void SplitCreatesSecondPane()
    {
        var document = Create();

        document.SplitResultsVerticallyCommand.Execute(null);

        Assert.Equal(ResultsPaneLayout.SplitVertical, document.ResultsLayout);
        Assert.True(document.IsResultsSplit);
        Assert.True(document.IsResultsSplitVertically);
        Assert.False(document.IsResultsSplitHorizontally);
        Assert.NotNull(document.SecondaryOutput);
    }

    [Fact]
    public void SameDirectionTwiceCollapsesBackToSingle()
    {
        var document = Create();
        document.SplitResultsVerticallyCommand.Execute(null);

        document.SplitResultsVerticallyCommand.Execute(null);

        Assert.Equal(ResultsPaneLayout.Single, document.ResultsLayout);
        Assert.False(document.IsResultsSplit);
    }

    [Fact]
    public void SwitchingDirectionReusesTheSamePaneInstance()
    {
        var document = Create();
        document.SplitResultsVerticallyCommand.Execute(null);
        var pane = document.SecondaryOutput;

        document.SplitResultsHorizontallyCommand.Execute(null);

        Assert.True(document.IsResultsSplitHorizontally);
        // 反复切方向不该堆对象：面板复用，只有排布变。
        Assert.Same(pane, document.SecondaryOutput);
    }

    [Fact]
    public void SecondaryPaneStartsOnADifferentTab()
    {
        var document = Create();
        document.SplitResultsVerticallyCommand.Execute(null);

        var secondary = document.SecondaryOutput!;

        // 两块停在同一页签等于没分屏，所以副面板默认挪到下一个页签。
        Assert.NotEqual(document.Output.SelectedTab, secondary.SelectedTab);
    }

    [Fact]
    public void PrimaryTabChangeDoesNotDragTheSecondaryPane()
    {
        var document = Create();
        document.SplitResultsVerticallyCommand.Execute(null);
        var secondary = document.SecondaryOutput!;
        var before = secondary.SelectedTab;

        document.Output.SelectTabWithoutLoading(OutputTab.Sql);

        Assert.Equal(OutputTab.Sql, document.Output.SelectedTab);
        Assert.Equal(before, secondary.SelectedTab);
    }

    [Fact]
    public async Task ResultsReachBothPanes()
    {
        var document = Create(
            async sink =>
            {
                await sink.WriteAsync(
                    QueryDoubles.Chunk(
                        ResultPayloadKind.Grid,
                        grid: new GridPayload(["A"], [["1"]], 1)),
                    CancellationToken.None);
            });

        document.SplitResultsVerticallyCommand.Execute(null);
        var secondary = document.SecondaryOutput!;

        await document.RunAsync();

        // 通知走 ForEachOutput：漏一处就会一块新一块旧，这类 bug 在界面上很难看出来。
        Assert.NotEmpty(document.Output.ResultSets);
        Assert.Equal(document.Output.ResultSets.Count, secondary.ResultSets.Count);
    }

    [Fact]
    public void FullScreenTogglesIndependentlyOfSplit()
    {
        var document = Create();
        Assert.False(document.IsResultsFullScreen);

        document.ToggleResultsFullScreenCommand.Execute(null);

        Assert.True(document.IsResultsFullScreen);
        // 全屏与分屏正交：全屏下仍可分屏，两块一起占满。
        document.SplitResultsVerticallyCommand.Execute(null);
        Assert.True(document.IsResultsSplit);
        Assert.True(document.IsResultsFullScreen);

        document.ToggleResultsFullScreenCommand.Execute(null);
        Assert.False(document.IsResultsFullScreen);
        Assert.True(document.IsResultsSplit);
    }

    [Fact]
    public async Task SplittingAfterARunFillsTheSecondaryPane()
    {
        var document = Create(
            async sink =>
            {
                await sink.WriteAsync(
                    QueryDoubles.Chunk(
                        ResultPayloadKind.Grid,
                        grid: new GridPayload(["A"], [["1"]], 1)),
                    CancellationToken.None);
            });

        await document.RunAsync();
        document.SplitResultsVerticallyCommand.Execute(null);

        // 副面板是分屏那一刻才建出来的：不主动重建一次，它会一直停在「暂无结果」。
        Assert.NotEmpty(document.SecondaryOutput!.ResultSets);
    }

    [Fact]
    public void LayoutNotificationArrivesOnlyAfterThePaneExists()
    {
        var document = Create();
        OutputPanelModel? seen = null;
        document.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ArcDocument.ResultsLayout))
            {
                seen = document.SecondaryOutput;
            }
        };

        document.SplitResultsVerticallyCommand.Execute(null);

        // 界面就是在收到这条通知时重排行列的：那一刻副面板必须已经在，
        // 否则只能按单面板排——表现是「点了分屏画面没动」。
        Assert.NotNull(seen);
    }

    private static ArcDocument Create(Func<IResultSink, Task>? execute = null) =>
        new(
            new StubCompiler(QueryDoubles.Success("ok")),
            new StubSessionFactory(execute ?? (_ => Task.CompletedTask)),
            QueryDoubles.Options,
            // 测试里没有消息循环，回写直接在当前线程执行。
            post: action => action());
}
