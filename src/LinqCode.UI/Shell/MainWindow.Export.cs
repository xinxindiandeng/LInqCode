using System.IO;
using System.Text;
using System.Windows;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Shell;

// 导出与复制：保存对话框放在窗口而不放在 ResultsView，后者才能保持无 Microsoft.Win32 依赖、可直接 new 出来测。
public partial class MainWindow
{

    /// <summary>
    /// 导出当前结果里的图表 SVG。没有图表时返回空列表，由调用方决定是否提示。
    /// </summary>
    /// <remarks>
    /// 保存对话框放这里而不是 <see cref="Results.ResultsView"/>：那个控件是纯展示，
    /// 不让它依赖 <c>Microsoft.Win32</c>，单元测试里才好直接 new 出来。
    /// </remarks>
    internal IReadOnlyList<string> ExportResultChartsSvg() => ExportResultCharts(LinqCode.Core.Charts.ChartExportFormat.Svg);

    internal IReadOnlyList<string> ExportResultChartsPng() => ExportResultCharts(LinqCode.Core.Charts.ChartExportFormat.Png);

    /// <summary>保存框 + 导出。两种格式只差「标题/过滤器/默认扩展名」，对话框逻辑只写一遍。</summary>
    private IReadOnlyList<string> ExportResultCharts(LinqCode.Core.Charts.ChartExportFormat format)
    {
        var view = ActiveResultsView();
        var charts = view?.ChartsInResults() ?? [];
        if (view is null || charts.Count == 0)
        {
            return [];
        }

        var png = format == LinqCode.Core.Charts.ChartExportFormat.Png;
        var extension = LinqCode.Core.Charts.ChartExport.ExtensionOf(format);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = (png
                    ? LocalizationHub.Current?["Results.ExportChartPng"]
                    : LocalizationHub.Current?["Results.ExportChartSvg"])
                ?? (png ? "导出图表 PNG" : "导出图表 SVG"),
            Filter = (png
                    ? LocalizationHub.Current?["Results.FileTypePng"]
                    : LocalizationHub.Current?["Results.FileTypeSvg"])
                ?? (png ? "PNG 图片|*.png" : "SVG 文件|*.svg"),
            DefaultExt = "." + extension,
            AddExtension = true,
            FileName = LinqCode.Core.Charts.ChartExport.SuggestFileName(
                charts[0],
                DateTimeOffset.Now,
                1,
                charts.Count,
                extension),
        };

        return dialog.ShowDialog(this) == true
            ? view.ExportCharts(dialog.FileName, format)
            : [];
    }

    /// <summary>
    /// 把当前结果区导出成一份独立 HTML 文件；取消或没有结果区时返回 null。
    /// </summary>
    /// <remarks>
    /// 内容直接取 WebView 正在显示的那份文档，不另写一套排版：另写就会导出「一份看起来像、
    /// 但图表和折叠层级对不上」的样张。
    /// </remarks>
    internal string? ExportResultsHtml()
    {
        if (ActiveResultsView() is not { } view)
        {
            return null;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = LocalizationHub.Current?["Results.ExportHtml"] ?? "导出结果 HTML…",
            Filter = LocalizationHub.Current?["Results.FileTypeHtml"] ?? "HTML 文件|*.html|所有文件|*.*",
            DefaultExt = ".html",
            AddExtension = true,
            FileName = "results.html",
        };

        if (dialog.ShowDialog(this) != true)
        {
            return null;
        }

        // 不写 BOM：文档头已声明 utf-8，带 BOM 时部分查看器会在页首多出一个方块。
        File.WriteAllText(dialog.FileName, view.BuildCurrentHtml(), new UTF8Encoding(false));
        return dialog.FileName;
    }

    /// <summary>把当前结果复制成富文本（HTML + 纯文本兜底）；没有结果区时返回 false。</summary>
    internal bool CopyResultsRichText()
    {
        if (ActiveResultsView() is not { } view)
        {
            return false;
        }

        view.CopyHtmlToClipboard();
        return true;
    }
}