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
    /// <summary>把当前结果里的图表导出成 SVG（与 WPF 端同一个内核方法、同一种文件命名）。</summary>
    internal Task ExportChartsAsync() => ExportChartsCoreAsync(ChartExportFormat.Svg);

    /// <summary>把当前结果里的图表导出成 PNG（位图，光栅化在本端完成、指令仍来自内核）。</summary>
    internal Task ExportChartsPngAsync() => ExportChartsCoreAsync(ChartExportFormat.Png);

    /// <summary>导出的公共流程：选文件 → 拿本地路径 → 逐张写 → 状态栏回执。</summary>
    /// <remarks>返回 <see cref="Task"/> 是为了让视图菜单与工具条按钮共用同一入口，且异常不会漏出 async void。</remarks>
    private async Task ExportChartsCoreAsync(ChartExportFormat format)
    {
        var charts = _output?.Results.OfType<ChartResult>().ToArray() ?? [];
        if (charts.Length == 0)
        {
            return;
        }

        var png = format == ChartExportFormat.Png;
        var extension = ChartExport.ExtensionOf(format);

        try
        {
            var top = TopLevel.GetTopLevel(this);
            if (top is null)
            {
                return;
            }

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = (png ? Loc?["Results.ExportChartPng"] : Loc?["Results.ExportChartSvg"])
                    ?? (png ? "导出图表 PNG" : "导出图表 SVG"),
                SuggestedFileName = ChartExport.SuggestFileName(
                    charts[0].Spec,
                    DateTimeOffset.Now,
                    1,
                    charts.Length,
                    extension),
                DefaultExtension = extension,
                FileTypeChoices =
                [
                    png
                        ? new FilePickerFileType(Loc?["Results.FileTypePng"] ?? "PNG 图片") { Patterns = ["*.png"] }
                        : new FilePickerFileType(Loc?["Results.FileTypeSvg"] ?? "SVG 文件") { Patterns = ["*.svg"] },
                    new FilePickerFileType(Loc?["Grid.FileTypeAll"] ?? "所有文件") { Patterns = ["*"] },
                ],
            }).ConfigureAwait(true);

            if (file is null)
            {
                return;
            }

            // 远端存储提供者没有本地路径：拿不到就明说，不要静默失败。
            var target = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(target))
            {
                if (_output is not null)
                {
                    _output.GridStatusText = Loc?["Results.ExportChartSvg.NoLocalPath"]
                        ?? "该位置不支持直接写文件，请选择本地文件夹。";
                }

                return;
            }

            var written = ExportChartsTo(target, format);
            if (_output is not null && written.Count > 0)
            {
                _output.GridStatusText = Loc?.Format("Results.ExportedCharts", written.Count, written[0])
                    ?? $"已导出 {written.Count} 张图表到 {written[0]}";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_output is not null)
            {
                _output.GridStatusText = ex.Message;
            }
        }
    }

    /// <summary>
    /// 无对话框的导出（文件选择之后的那一步）。
    /// </summary>
    /// <remarks>
    /// 拆出来是为了让离屏验收能真的写出文件：截图脚本点不了系统对话框，
    /// 只测「按钮存在」等于什么都没测。
    /// </remarks>
    internal IReadOnlyList<string> ExportChartsTo(string targetPath) =>
        ExportChartsTo(targetPath, ChartExportFormat.Svg);

    internal IReadOnlyList<string> ExportChartsTo(string targetPath, ChartExportFormat format)
    {
        var charts = _output?.Results.OfType<ChartResult>().ToArray() ?? [];
        if (charts.Length == 0)
        {
            return [];
        }

        var specs = charts.Select(chart => chart.Spec).ToArray();
        return format == ChartExportFormat.Png
            ? ChartPngWriter.WriteAll(specs, targetPath, IsDarkTheme())
            : ChartExport.WriteAll(specs, targetPath, IsDarkTheme());
    }

    /// <summary>导出配色跟随当前主题：深色界面上导出一张白底图，贴进报告会格外扎眼。</summary>
    private bool IsDarkTheme() => ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
}
