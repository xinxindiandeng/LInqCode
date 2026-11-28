using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Platform;
using LinqCode.Arc.Rendering;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Output;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class OutputPane
{
    /// <summary>
    /// 自动滚动结果到末尾：结果集合变化后贴底（参考实现的 <c>Auto Scroll Results to End</c>）。
    /// </summary>
    /// <remarks>
    /// 与调试输出的「贴底跟随」不同，这里是**无条件**贴底：那个是「用户在翻历史就别拽」，
    /// 这个开关是用户显式要求「新的输出我都要看到」，两种语义不能共用一套判断。
    /// </remarks>
    public bool AutoScrollToEnd { get; set; }

    /// <summary>执行一条结果滚动命令（参考实现的「Scroll Results …」命令族）。</summary>
    /// <remarks>
    /// 像素换算走内核 <see cref="ResultScroll.Measure"/>，与 WPF 端同一份：
    /// 「半页」在两端都是视口的一半，「一页」都留一行重叠。
    /// </remarks>
    public void ScrollResults(ResultScrollAction action)
    {
        if (_output is null || !_output.IsResultsTab)
        {
            // 不在结果页签时不动：其它页签的滚动位置与结果区互不相干。
            return;
        }

        var host = _output.IsGridOnly ? (Control)ResultsGrid : ResultsScroll;
        if (!host.IsEffectivelyVisible)
        {
            return;
        }

        var scroll = host as ScrollViewer
            ?? host.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroll is null)
        {
            return;
        }

        var maxX = Math.Max(scroll.Extent.Width - scroll.Viewport.Width, 0);
        var maxY = Math.Max(scroll.Extent.Height - scroll.Viewport.Height, 0);
        var target = ResultScroll.Apply(
            action,
            scroll.Offset.X,
            scroll.Offset.Y,
            scroll.Viewport.Height,
            maxX,
            maxY);
        scroll.Offset = new Vector(target.X, target.Y);
    }

    /// <summary>
    /// 滚到「编辑器光标行对应的结果块」（参考实现的 <c>Scroll Results from Editor</c>）。
    /// </summary>
    /// <remarks>
    /// 映射规则在内核 <see cref="ResultScroll.FindSourceIndex"/>，与 WPF 端同一份；
    /// 纯表格页（<c>IsGridOnly</c>）没有块坐标，退回滚到末尾。
    /// </remarks>
    public void ScrollResultsToSourceLine(int line)
    {
        if (_output is null || !_output.IsResultsTab)
        {
            return;
        }

        if (_output.IsGridOnly)
        {
            ScrollResults(ResultScrollAction.ToEnd);
            return;
        }

        var index = ResultScroll.FindSourceIndex(
            _output.Results.Select(result => result.SourceLine).ToArray(),
            line);
        if (index < 0)
        {
            ScrollResults(ResultScrollAction.ToEnd);
            return;
        }

        if (ResultsItems.ContainerFromIndex(index) is Control container)
        {
            container.BringIntoView();
            return;
        }

        ScrollResults(ResultScrollAction.ToEnd);
    }

    /// <summary>当前结果区的滚动偏移（离屏验收用：只断言「滚了没」不看数字，等于没验）。</summary>
    internal (double X, double Y) ScrollOffset()
    {
        var host = _output?.IsGridOnly == true ? (Control)ResultsGrid : ResultsScroll;
        var scroll = host as ScrollViewer
            ?? host.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        return scroll is null ? (0, 0) : (scroll.Offset.X, scroll.Offset.Y);
    }

    /// <summary>把键盘焦点交给结果区：结果页可见、未折叠时返回 true。</summary>
    /// <remarks>
    /// 结果区能拿到焦点是「键盘滚结果」的前提：ScrollViewer 只有自己持有焦点时才吃
    /// PageUp/PageDown/Home/End，否则这些键落在编辑器上、表现为「结果一动不动」。
    /// </remarks>
    internal bool FocusResults()
    {
        if (_output is null || _output.IsCollapsed || !_output.IsResultsTab)
        {
            return false;
        }

        Control target = _output.IsGridOnly ? ResultsGrid : ResultsScroll;
        return target.IsEffectivelyVisible && target.Focus(NavigationMethod.Unspecified);
    }

    /// <summary>结果区当前是否持有键盘焦点（离屏验收与状态提示用）。</summary>
    internal bool ResultsHaveFocus
    {
        get
        {
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            return focused is Visual visual
                && visual.GetSelfAndVisualAncestors().Any(ancestor => ancestor == ResultsScroll || ancestor == ResultsGrid);
        }
    }

    /// <summary>
    /// 执行结束后把焦点交给结果区。
    /// </summary>
    /// <remarks>
    /// 只在焦点<b>不在编辑器</b>时抢：F5 连续改代码时焦点必须留在编辑器，
    /// 否则下一次敲字掉进滚动控件、表现为「输入消失」。从工具条/菜单触发运行时焦点在按钮上，
    /// 这时把焦点交给结果区，PageDown 立刻可用，不必先点一下结果。
    /// </remarks>
    private void OnOutputPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OutputPanelModel.IsRunning) || _output?.IsRunning != false)
        {
            return;
        }

        // 结果刚落地、布局还没跑完：等一轮再抢，否则 ScrollViewer 的可滚动范围还是旧的。
        Dispatcher.UIThread.Post(TryFocusResultsAfterRun, DispatcherPriority.Background);
    }

    private void TryFocusResultsAfterRun()
    {
        if (_output is null || _output.Results.Count == 0 || IsFocusInsideEditor())
        {
            return;
        }

        FocusResults();
    }

    private bool IsFocusInsideEditor()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        return focused is Visual visual
            && visual.GetSelfAndVisualAncestors().Any(ancestor => ancestor is AvaloniaEdit.TextEditor);
    }

    /// <summary>结果区内的键盘滚动：与「视图 → 滚动结果」菜单同一套动作。</summary>
    private void OnResultsScrollKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            return;
        }

        ResultScrollAction? action = e.Key switch
        {
            Key.PageUp => ResultScrollAction.PageUp,
            Key.PageDown => ResultScrollAction.PageDown,
            Key.Home => ResultScrollAction.ToStart,
            Key.End => ResultScrollAction.ToEnd,
            Key.Up => ResultScrollAction.LineUp,
            Key.Down => ResultScrollAction.LineDown,
            Key.Left => ResultScrollAction.Left,
            Key.Right => ResultScrollAction.Right,
            _ => null,
        };

        if (action is not { } scroll)
        {
            return;
        }

        // 已经有人处理过（ScrollViewer 内建翻页）就不再滚第二次：滚两页比滚不动更难解释。
        if (e.Handled)
        {
            return;
        }

        ScrollResults(scroll);
        e.Handled = true;
    }

    private void OnResultsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!AutoScrollToEnd)
        {
            return;
        }

        // 集合刚换，布局还没跑完：量出来的 Extent 是旧值，滚到的位置会偏。
        Dispatcher.UIThread.Post(() => ScrollResults(ResultScrollAction.ToEnd), DispatcherPriority.Background);
    }
}
