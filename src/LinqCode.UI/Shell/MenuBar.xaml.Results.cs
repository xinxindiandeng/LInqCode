using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Text;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Shell;

public partial class MenuBar : UserControl
{
    // 结果面板菜单：嵌套层级、自动滚动、图表导出（SVG/PNG）、取消停靠、导出 HTML、复制富文本。
    /// <summary>视图菜单的「滚动结果」子菜单：Tag 就是 <see cref="ResultScrollAction"/> 的名字。</summary>
    private void OnResultsNestingClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        if (Window.GetWindow(this) is not MainWindow window
            || !int.TryParse(tag, System.Globalization.NumberStyles.Integer,
                             System.Globalization.CultureInfo.InvariantCulture, out var level))
        {
            return;
        }

        // WPF 的可勾选菜单项点击时会自己翻一次本地值：点「已经勾着的那一项」会先变成未勾，
        // 而层级没变、绑定不会重新推值，于是留下一个假空勾。这里显式补回来。
        if (sender is MenuItem item)
        {
            item.IsChecked = true;
        }

        window.SetResultsNestingLevel(level);
    }

    private void OnResultsScrollClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        if (Window.GetWindow(this) is not MainWindow window)
        {
            return;
        }

        // FromEditor 是唯一的非枚举动作：按光标行定位到对应结果块（块来自哪个 Dump 调用行）。
        if (string.Equals(tag, "FromEditor", StringComparison.Ordinal))
        {
            window.ScrollResultsToEditorLine();
            return;
        }

        if (Enum.TryParse<ResultScrollAction>(tag, ignoreCase: false, out var action))
        {
            window.ScrollResults(action);
        }
    }

    private void OnAutoScrollResultsClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not MenuItem item || Window.GetWindow(this) is not MainWindow window)
        {
            return;
        }

        if (window.ActiveResultsView() is not { } view)
        {
            // 没有结果区时把勾去掉：留着勾会让人以为「开了但没生效」。
            item.IsChecked = false;
            return;
        }

        view.AutoScrollToEnd = item.IsChecked;
    }

    private void OnExportChartsClicked(object sender, System.Windows.RoutedEventArgs e) =>
        ExportCharts(LinqCode.Core.Charts.ChartExportFormat.Svg);

    private void OnExportChartsPngClicked(object sender, System.Windows.RoutedEventArgs e) =>
        ExportCharts(LinqCode.Core.Charts.ChartExportFormat.Png);

    /// <summary>导出菜单的公共收尾：取消与「本来就没图」都不弹错误，只有写盘失败才上报。</summary>
    private void ExportCharts(LinqCode.Core.Charts.ChartExportFormat format)
    {
        if (Window.GetWindow(this) is not MainWindow window)
        {
            return;
        }

        var png = format == LinqCode.Core.Charts.ChartExportFormat.Png;
        try
        {
            var written = png ? window.ExportResultChartsPng() : window.ExportResultChartsSvg();
            if (written.Count == 0)
            {
                // 没有图表（或用户在对话框里取消）：什么都不做，也不弹错误——
                // 「结果里本来就没图」是正常状态。
                return;
            }

            var text = LocalizationHub.Current?.Format("Results.ExportedCharts", written.Count, written[0])
                ?? $"已导出 {written.Count} 张图表到 {written[0]}";
            if (DataContext is MainViewModel viewModel)
            {
                viewModel.StatusText = text;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (DataContext as MainViewModel)?.ReportUiError(ex, png ? "ExportChartPng" : "ExportChartSvg");
        }
    }

    /// <summary>开/关第二显示器上的结果镜像窗口。</summary>
    private void OnUndockResultsClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window)
        {
            window.ToggleResultsFloating();
        }
    }

    /// <summary>导出当前结果区的整页 HTML；取消保存不提示，写盘失败才上报。</summary>
    private void OnExportResultsHtmlClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is not MainWindow window)
        {
            return;
        }

        try
        {
            var path = window.ExportResultsHtml();
            if (path is null)
            {
                return;
            }

            if (DataContext is MainViewModel viewModel)
            {
                viewModel.StatusText = LocalizationHub.Current?.Format("Results.HtmlExported", path)
                    ?? $"已导出结果到 {path}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (DataContext as MainViewModel)?.ReportUiError(ex, "ExportResultsHtml");
        }
    }

    /// <summary>复制结果为富文本（CF_HTML + 纯文本兜底）。</summary>
    private void OnCopyResultsRichTextClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow window
            && window.CopyResultsRichText()
            && DataContext is MainViewModel viewModel)
        {
            viewModel.StatusText = LocalizationHub.Current?["Results.CopiedRichText"] ?? "已把结果复制为富文本";
        }
    }
}
