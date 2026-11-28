using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Converters;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 结果区分屏与全屏：标签上的状态、以及把这些状态翻成行列的转换器。
/// </summary>
/// <remarks>
/// 转换器单独测是因为它承担了「三种排布共用一块 3×3 网格」的全部算术：
/// 算错一格的表现是「分屏后右半边空白」，靠看代码很难发现，靠截图又只能事后发现。
/// </remarks>
public sealed class ResultsLayoutTests
{
    [Fact]
    public void TabStartsAsSinglePane()
    {
        var tab = CreateTab();

        Assert.Equal(ResultsPaneLayout.Single, tab.ResultsLayout);
        Assert.False(tab.IsResultsSplit);
        Assert.False(tab.IsResultsFullScreen);
        Assert.True(tab.IsEditorRowVisible);
    }

    [Fact]
    public void TogglingSameDirectionCollapses()
    {
        var tab = CreateTab();

        tab.ResultsLayout = tab.ResultsLayout.Toggle(ResultsPaneLayout.SplitVertical);
        Assert.True(tab.IsResultsSplitVertically);

        tab.ResultsLayout = tab.ResultsLayout.Toggle(ResultsPaneLayout.SplitVertical);
        Assert.Equal(ResultsPaneLayout.Single, tab.ResultsLayout);
        Assert.False(tab.IsResultsSplit);
    }

    [Fact]
    public void SwitchingDirectionSwitchesTheFlags()
    {
        var tab = CreateTab();
        tab.ResultsLayout = ResultsPaneLayout.SplitVertical;

        tab.ResultsLayout = tab.ResultsLayout.Toggle(ResultsPaneLayout.SplitHorizontal);

        Assert.True(tab.IsResultsSplitHorizontally);
        Assert.False(tab.IsResultsSplitVertically);
    }

    [Fact]
    public void FullScreenHidesToolbarAndEditorRows()
    {
        var tab = CreateTab();

        tab.IsResultsFullScreen = true;

        Assert.False(tab.IsEditorRowVisible);
        Assert.False(tab.IsToolbarRowVisible);
    }

    [Fact]
    public void SinglePaneGivesOneStarAndNoSplitter()
    {
        var length = new ResultsSplitLengthConverter();

        Assert.Equal(new GridLength(1, GridUnitType.Star), Length(length, ResultsPaneLayout.Single, "Row:0"));
        Assert.Equal(new GridLength(0), Length(length, ResultsPaneLayout.Single, "Row:1"));
        Assert.Equal(new GridLength(0), Length(length, ResultsPaneLayout.Single, "Col:2"));
    }

    [Fact]
    public void VerticalSplitUsesColumns()
    {
        var length = new ResultsSplitLengthConverter();

        // 垂直拆分 = 分割线竖着 → 左右两栏，行方向退化成一整格。
        Assert.Equal(new GridLength(1, GridUnitType.Star), Length(length, ResultsPaneLayout.SplitVertical, "Col:0"));
        Assert.Equal(new GridLength(5), Length(length, ResultsPaneLayout.SplitVertical, "Col:1"));
        Assert.Equal(new GridLength(1, GridUnitType.Star), Length(length, ResultsPaneLayout.SplitVertical, "Col:2"));
        Assert.Equal(new GridLength(0), Length(length, ResultsPaneLayout.SplitVertical, "Row:1"));
    }

    [Fact]
    public void HorizontalSplitUsesRows()
    {
        var length = new ResultsSplitLengthConverter();

        Assert.Equal(new GridLength(5), Length(length, ResultsPaneLayout.SplitHorizontal, "Row:1"));
        Assert.Equal(new GridLength(1, GridUnitType.Star), Length(length, ResultsPaneLayout.SplitHorizontal, "Row:2"));
        Assert.Equal(new GridLength(0), Length(length, ResultsPaneLayout.SplitHorizontal, "Col:1"));
    }

    [Fact]
    public void SecondaryPaneMovesToThirdSlotOnlyInItsOwnAxis()
    {
        var index = new ResultsSplitIndexConverter();

        // 主面板永远在 (0,0)；副面板在「哪一轴」分屏就摆到那一轴的第 3 格。
        Assert.Equal(0, Index(index, ResultsPaneLayout.Single, "Row:Secondary"));
        Assert.Equal(0, Index(index, ResultsPaneLayout.Single, "Col:Splitter"));
        Assert.Equal(2, Index(index, ResultsPaneLayout.SplitVertical, "Col:Secondary"));
        Assert.Equal(0, Index(index, ResultsPaneLayout.SplitVertical, "Row:Secondary"));
        Assert.Equal(1, Index(index, ResultsPaneLayout.SplitHorizontal, "Row:Splitter"));
        Assert.Equal(2, Index(index, ResultsPaneLayout.SplitHorizontal, "Row:Secondary"));
    }

    [Fact]
    public void SplitterResizeDirectionFollowsTheAxis()
    {
        var converter = new ResultsSplitResizeDirectionConverter();

        Assert.Equal(
            GridResizeDirection.Columns,
            converter.Convert(ResultsPaneLayout.SplitVertical, typeof(GridResizeDirection), null, CultureInfo.InvariantCulture));
        Assert.Equal(
            GridResizeDirection.Rows,
            converter.Convert(ResultsPaneLayout.SplitHorizontal, typeof(GridResizeDirection), null, CultureInfo.InvariantCulture));
        Assert.Equal(
            GridResizeDirection.Auto,
            converter.Convert(ResultsPaneLayout.Single, typeof(GridResizeDirection), null, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ResultsRowHeightPrefersFullScreenOverTheUsualShare()
    {
        var converter = new ResultsRowHeightConverter();

        Assert.Equal(new GridLength(0), Height(converter, shown: false, fullScreen: false));
        Assert.Equal(new GridLength(0.45, GridUnitType.Star), Height(converter, shown: true, fullScreen: false));
        Assert.Equal(new GridLength(1, GridUnitType.Star), Height(converter, shown: true, fullScreen: true));
        // 面板被隐藏时全屏不该让它冒出来。
        Assert.Equal(new GridLength(0), Height(converter, shown: false, fullScreen: true));
    }

    private static GridLength Length(ResultsSplitLengthConverter converter, ResultsPaneLayout layout, string parameter) =>
        (GridLength)converter.Convert(layout, typeof(GridLength), parameter, CultureInfo.InvariantCulture)!;

    private static int Index(ResultsSplitIndexConverter converter, ResultsPaneLayout layout, string parameter) =>
        (int)converter.Convert(layout, typeof(int), parameter, CultureInfo.InvariantCulture)!;

    private static GridLength Height(ResultsRowHeightConverter converter, bool shown, bool fullScreen) =>
        (GridLength)converter.Convert(
            [shown, fullScreen],
            typeof(GridLength),
            null,
            CultureInfo.InvariantCulture)!;

    private static QueryTabViewModel CreateTab() =>
        new(
            QueryDocument.Parse("<Query Kind=\"Statements\" />\n\n1 + 1"),
            filePath: null,
            Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans")));
}
