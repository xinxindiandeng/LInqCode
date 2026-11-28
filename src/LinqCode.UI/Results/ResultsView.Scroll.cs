using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.UI.Debugging;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    /// <summary>
    /// 执行一条结果滚动命令（参考实现的「Scroll Results …」命令族）。
    /// </summary>
    /// <remarks>
    /// 滚动的目标由「当前哪个宿主在显示」决定，而不是由调用方指定：
    /// 结果页在 WebView 里时是文档级滚动（<c>window.scrollBy</c>），
    /// WebView2 缺运行时降级成 <c>TextBox</c>、纯表格结果用原生网格，
    /// 这两种情况下的「一页」是控件视口，不是窗口高度 —— 所以像素换算统一走
    /// <see cref="ResultScroll.Measure"/>，宿主只负责落地。
    /// </remarks>
    public void ScrollResults(ResultScrollAction action)
    {
        if (_collapsed || _activeTab != "results")
        {
            // 别的页签（表达式树 / SQL / 检查 / 语法树）不共享结果区的滚动位置，滚了也看不见。
            return;
        }

        if (WebView.Visibility == Visibility.Visible && _webViewReady && WebView.CoreWebView2 is not null)
        {
            ExecuteScrollScript(ResultScroll.BuildScript(action));
            return;
        }

        if (FallbackBox.Visibility == Visibility.Visible)
        {
            ScrollNative(FallbackBox, action);
            return;
        }

        if (GridHost.Visibility == Visibility.Visible)
        {
            ScrollNative(GridResults, action);
        }
    }

    /// <summary>
    /// 滚到「编辑器光标行对应的结果块」（参考实现的 <c>Scroll Results from Editor</c>）。
    /// </summary>
    /// <remarks>
    /// 块与行的对应关系来自 <see cref="ResultChunk.SourceLine"/>（<c>Dump</c> 用
    /// <c>[CallerLineNumber]</c> 取得，已按 <c>#line</c> 映射回查询文件）。
    /// 纯文本/网格降级宿主没有块坐标，退回「滚到末尾」—— 与旧行为一致，不做假定位。
    /// </remarks>
    public void ScrollToSourceLine(int line)
    {
        if (_collapsed || _activeTab != "results")
        {
            return;
        }

        var index = ResultScroll.FindSourceIndex(
            CurrentChunks().Select(chunk => chunk.SourceLine).ToArray(),
            line);

        if (index >= 0 && WebView.Visibility == Visibility.Visible && _webViewReady && WebView.CoreWebView2 is not null)
        {
            ExecuteScrollScript(
                $"var el=document.querySelector('[data-lp-index=\"{index}\"]');" +
                "if(el){el.scrollIntoView({block:'start'});}");
            return;
        }

        ScrollResults(ResultScrollAction.ToEnd);
    }

    private async void ExecuteScrollScript(string script)
    {
        try
        {
            await WebView.CoreWebView2!.ExecuteScriptAsync(script).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // 导航尚未完成时脚本会失败；这属于「按了一下没反应」，不该弹窗打断。
            Debug.WriteLine($"结果滚动脚本失败：{ex}");
        }
    }

    /// <summary>非 WebView 宿主：直接用内层 <see cref="ScrollViewer"/> 的偏移量。</summary>
    private static void ScrollNative(DependencyObject host, ResultScrollAction action)
    {
        var viewer = FindScrollViewer(host);
        if (viewer is null)
        {
            return;
        }

        // 目标位置由内核算（含夹取）：WebView 的 scrollBy 不会自己夹，两端要在同一处收口。
        var (x, y) = ResultScroll.Apply(
            action,
            viewer.HorizontalOffset,
            viewer.VerticalOffset,
            viewer.ViewportHeight,
            viewer.ScrollableWidth,
            viewer.ScrollableHeight);
        viewer.ScrollToHorizontalOffset(x);
        viewer.ScrollToVerticalOffset(y);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer self)
        {
            return self;
        }

        // 只在模板的可视子树里找一层就够：TextBox / DataGrid 的滚动条都由模板提供，
        // 属于逻辑子元素之外的生成物，FindName 拿不到。
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(root, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

}
