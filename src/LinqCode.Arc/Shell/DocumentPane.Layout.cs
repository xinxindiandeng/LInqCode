using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    /// <summary>
    /// 结果面板显隐 + 全屏。行高用代码改，因为 GridLength 不是可绑定属性；
    /// 隐藏时把分隔条也收掉，否则会留下一条能拖但拖不出东西的横线。
    /// </summary>
    /// <remarks>
    /// 全屏与显隐必须合成一个出口：两者都要改同一批行高，分成两个方法就会互相覆盖，
    /// 谁后跑谁赢（典型症状是「点了全屏没反应，再点一次才生效」）。
    /// </remarks>
    private void ApplyResultsVisibility()
    {
        var visible = _settings?.IsResultsVisible ?? true;

        // 全屏只在结果可见时有意义：结果藏起来还压掉编辑器，用户会看到一片空白。
        var fullScreen = visible && (_document?.IsResultsFullScreen ?? false);

        if (!visible && RootGrid.RowDefinitions[ResultsRow].Height.Value > 0)
        {
            _resultsHeight = RootGrid.RowDefinitions[ResultsRow].Height;
        }

        // 全屏把工具栏、查找条、编辑器、分隔条一起压平，结果区独占整块面板；
        // 退出时必须把编辑器写回星号——写死高度那次整块视口空白（见行常量的注释）。
        RootGrid.RowDefinitions[ToolbarRow].Height = fullScreen ? new GridLength(0) : GridLength.Auto;
        RootGrid.RowDefinitions[FindRow].Height = fullScreen ? new GridLength(0) : GridLength.Auto;
        RootGrid.RowDefinitions[EditorRow].Height = fullScreen
            ? new GridLength(0)
            : new GridLength(1, GridUnitType.Star);

        ResultsSplitter.IsVisible = visible && !fullScreen;
        OutputPanel.IsVisible = visible;
        RootGrid.RowDefinitions[SplitterRow].Height = visible && !fullScreen
            ? new GridLength(5)
            : new GridLength(0);
        RootGrid.RowDefinitions[ResultsRow].Height = !visible
            ? new GridLength(0)
            : fullScreen
                ? new GridLength(1, GridUnitType.Star)
                : _resultsHeight;

        ApplyResultsSplit(visible);
    }

    /// <summary>
    /// 结果区的分屏排布：单面板 / 左右两栏 / 上下两行。
    /// </summary>
    /// <remarks>
    /// 行列与子元素位置只在这里改：方向一变就要在「换行」和「换列」之间切换，
    /// 数据绑定表达不了这种二选一，所以宁可写成一段过程代码。
    /// <para>
    /// 每次分支都把行列定义整体重建（而不是只加不减），否则从三行切回一列时会残留
    /// 上次的行数，结果是结果区下面多出一条空白。
    /// </para>
    /// </remarks>
    private void ApplyResultsSplit(bool visible)
    {
        // 副面板还没建出来（或结果区被隐藏）就一律按单面板排：宁可少显示一块，
        // 也不要拿一个空 DataContext 去排双栏——那会是「右半边空白」的假分屏。
        var secondary = visible ? _document?.SecondaryOutput : null;
        var layout = secondary is null ? ResultsPaneLayout.Single : _document!.ResultsLayout;

        var vertical = layout == ResultsPaneLayout.SplitVertical;
        var horizontal = layout == ResultsPaneLayout.SplitHorizontal;

        if (!ReferenceEquals(SecondaryOutputPanel.DataContext, secondary))
        {
            SecondaryOutputPanel.DataContext = secondary;
        }

        SecondaryOutputPanel.IsVisible = vertical || horizontal;
        ResultsPaneSplitter.IsVisible = vertical || horizontal;

        if (horizontal)
        {
            ResultsHost.RowDefinitions.Clear();
            ResultsHost.RowDefinitions.Add(new RowDefinition(Star()));
            ResultsHost.RowDefinitions.Add(new RowDefinition(new GridLength(5)));
            ResultsHost.RowDefinitions.Add(new RowDefinition(Star()));

            ResultsHost.ColumnDefinitions.Clear();
            ResultsHost.ColumnDefinitions.Add(new ColumnDefinition(Star()));

            PlaceResults(OutputPanel, 0, 0);
            PlaceResults(ResultsPaneSplitter, 1, 0);
            PlaceResults(SecondaryOutputPanel, 2, 0);
            ResultsPaneSplitter.ResizeDirection = GridResizeDirection.Rows;
        }
        else if (vertical)
        {
            ResultsHost.ColumnDefinitions.Clear();
            ResultsHost.ColumnDefinitions.Add(new ColumnDefinition(Star()));
            ResultsHost.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(5)));
            ResultsHost.ColumnDefinitions.Add(new ColumnDefinition(Star()));

            ResultsHost.RowDefinitions.Clear();
            ResultsHost.RowDefinitions.Add(new RowDefinition(Star()));

            PlaceResults(OutputPanel, 0, 0);
            PlaceResults(ResultsPaneSplitter, 0, 1);
            PlaceResults(SecondaryOutputPanel, 0, 2);
            ResultsPaneSplitter.ResizeDirection = GridResizeDirection.Columns;
        }
        else
        {
            ResultsHost.RowDefinitions.Clear();
            ResultsHost.RowDefinitions.Add(new RowDefinition(Star()));
            ResultsHost.ColumnDefinitions.Clear();
            ResultsHost.ColumnDefinitions.Add(new ColumnDefinition(Star()));

            // 定义已缩成 1×1，隐藏的副面板与分隔条也必须归位：
            // 残留的行列索引（如 Row=2）会让下一次布局测量取定义越界，抛 ArgumentOutOfRange。
            PlaceResults(OutputPanel, 0, 0);
            PlaceResults(ResultsPaneSplitter, 0, 0);
            PlaceResults(SecondaryOutputPanel, 0, 0);
        }
    }

    private static GridLength Star() => new(1, GridUnitType.Star);

    /// <summary>分屏时把某块控件摆到宿主的第几行第几列。</summary>
    private static void PlaceResults(Control control, int row, int column)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
    }

    private void SyncTextFromDocument()
    {
        if (_document is null || _syncingText || EditorBox.Text == _document.Code)
        {
            return;
        }

        _syncingText = true;
        try
        {
            EditorBox.Text = _document.Code;
        }
        finally
        {
            _syncingText = false;
        }
    }

}
