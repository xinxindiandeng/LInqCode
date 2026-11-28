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
    private void OnDebugChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LinqCode.Arc.Services.Debugging.ArcDebugController.OutputLines))
        {
            FollowDebugOutput();
        }
    }

    /// <summary>
    /// 新输出到来时贴着底部走；用户往上翻历史就不拽——离底部超过两行视为在翻，
    /// 再拉回底部要等下一次输出恰好把视图留在底部。
    /// </summary>
    private void FollowDebugOutput()
    {
        var list = DebugOutputList;
        if (list.ItemCount == 0)
        {
            return;
        }

        // 整表替换后布局还没跑完，先等一拍再判断位置与滚动。
        Dispatcher.UIThread.Post(() =>
        {
            var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (scroll is null)
            {
                return;
            }

            var atBottom = scroll.Extent.Height <= scroll.Viewport.Height
                || scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 40;
            if (atBottom)
            {
                list.ScrollIntoView(list.ItemCount - 1);
            }
        }, DispatcherPriority.Background);
    }

    /// <summary>复制整段输出（行渲染后 TextBlock 不可选中，复制走头部按钮）。</summary>
    private void OnCopyDebugOutputClick(object? sender, RoutedEventArgs e)
    {
        var text = _output?.Debug.OutputText;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        new AvaloniaClipboardBackend().SetText(text);
    }

    /// <summary>AI 输入框：Ctrl+Enter 发送，普通回车留给换行。</summary>
    private void OnAiInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _output?.Ai?.SendCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>监视输入框回车提交：与 WPF 版的 KeyBinding 同语义，提交后输入框清空（由服务层做）。</summary>
    private void OnWatchInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _output is not { } output)
        {
            return;
        }

        output.Debug.AddWatchCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>删除监视列表里选中的那一行。</summary>
    private void OnRemoveWatchClick(object? sender, RoutedEventArgs e)
    {
        if (_output is { } output && WatchList.SelectedItem is ArcDebugWatchItem item)
        {
            output.Debug.RemoveWatchCommand.Execute(item);
        }
    }

    // ------------------------------------------------------------------ 调试面板

    private void OnBreakpointDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ArcBreakpointItem breakpoint })
        {
            _output?.Debug.ActivateBreakpoint(breakpoint);
        }
    }

    private void OnFrameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ArcDebugFrame frame })
        {
            _output?.Debug.ActivateFrame(frame);
        }
    }

    private void OnRemoveBreakpointClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ArcBreakpointItem breakpoint })
        {
            _output?.Debug.RemoveBreakpointCommand.Execute(breakpoint.Line);
        }
    }
}
