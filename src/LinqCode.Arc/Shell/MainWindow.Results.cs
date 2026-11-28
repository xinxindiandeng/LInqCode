using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    // ------------------------------------------------------------------ 标签

    /// <summary>
    /// 当前标签的输出面板（只有可见的那个 DocumentPane 里的才算）。
    /// </summary>
    /// <remarks>
    /// 每个文档都有一份常驻的输出面板，只切 <c>IsVisible</c>；验收脚本要看的是「眼前这一个」。
    /// </remarks>
    private OutputPane? ActiveOutputPane()
    {        foreach (var pane in this.GetVisualDescendants().OfType<DocumentPane>())
        {
            if (!pane.IsVisible)
            {
                continue;
            }

            var output = pane.FindControl<OutputPane>("OutputPanel");
            if (output is not null)
            {
                return output;
            }
        }

        return null;
    }

    /// <summary>视图菜单「取消停靠到第二显示器」：开/关当前文档的输出镜像窗口。</summary>
    private void OnUndockResultsClick(object? sender, RoutedEventArgs e)
    {
        if (_floatingResults is not null)
        {
            _floatingResults.Close();
            return;
        }

        if (_shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        _floatingResults = new ResultsFloatingWindow(document.Output, document.Title);
        _floatingResults.Closed += (_, _) => _floatingResults = null;
        _floatingResults.Show();
    }

    /// <summary>视图菜单「滚动结果」的分派点：Tag 就是 <see cref="LinqCode.Core.Results.ResultScrollAction"/> 的名字。</summary>
    private void OnResultsScrollClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        // FromEditor：按编辑器光标行定位到对应结果块（块记录自己来自哪个 Dump 调用行）。
        if (string.Equals(tag, "FromEditor", StringComparison.Ordinal))
        {
            var line = ActiveDocumentPane()?.CaretLine ?? 1;
            ActiveOutputPane()?.ScrollResultsToSourceLine(line);
            return;
        }

        if (Enum.TryParse<LinqCode.Core.Results.ResultScrollAction>(tag, ignoreCase: false, out var action))
        {
            ActiveOutputPane()?.ScrollResults(action);
        }
    }

    /// <summary>视图菜单「折叠结果嵌套层级」的分派点：Tag 就是层级（-1 = 全部展开）。</summary>
    private void OnResultsNestingClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }
            || !int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level)
            || _shell?.Documents.SelectedDocument is not { } document)
        {
            return;
        }

        // 重排要遍历本轮所有结果块，放到后台线程做；这里不等它，状态栏回执由那一边写。
        _ = ApplyResultsNestingAsync(document, level);
    }

    private async Task ApplyResultsNestingAsync(ArcDocument document, int level)
    {
        try
        {
            await document.SetResultsNestingLevelAsync(level).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // 重排失败不该静默：状态栏写一句，用户至少知道「点了但没生效」。
            document.ReportStatus(ex.Message);
            return;
        }

        var hub = ArcLocalizationHub.Current;
        document.ReportStatus(level == LinqCode.Core.Results.ResultNesting.ShowAll
            ? hub?["Results.Nesting.All"] ?? "已展开所有嵌套层级"
            : hub?.Format("Results.Nesting.Applied", level) ?? $"结果已折叠到 {level} 层嵌套");
    }

    private void OnAutoScrollResultsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem item)
        {
            return;
        }

        var output = ActiveOutputPane();
        if (output is null)
        {
            // 没有结果面板时把勾去掉，避免「勾着但没生效」。
            item.IsChecked = false;
            return;
        }

        output.AutoScrollToEnd = item.IsChecked;
    }

    private async void OnExportChartsClick(object? sender, RoutedEventArgs e)
    {
        var output = ActiveOutputPane();
        if (output is null)
        {
            return;
        }

        await output.ExportChartsAsync().ConfigureAwait(true);
    }

    private async void OnExportChartsPngClick(object? sender, RoutedEventArgs e)
    {
        var output = ActiveOutputPane();
        if (output is null)
        {
            return;
        }

        await output.ExportChartsPngAsync().ConfigureAwait(true);
    }

    private async void OnExportResultsHtmlClick(object? sender, RoutedEventArgs e)
    {
        if (ActiveOutputPane() is { } output)
        {
            await output.ExportResultsHtmlAsync().ConfigureAwait(true);
        }
    }

    private async void OnCopyResultsRichTextClick(object? sender, RoutedEventArgs e)
    {
        if (ActiveOutputPane() is { } output)
        {
            await output.CopyResultsRichTextAsync().ConfigureAwait(true);
        }
    }

}
