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
    /// <summary>当前结果的整页 HTML（导出与富文本复制共用同一份生成器）。</summary>
    internal string BuildResultsHtml() =>
        ResultsHtml.BuildDocument(_output?.Results.ToArray() ?? [], IsDarkTheme());

    /// <summary>当前结果的纯文本形态（剪贴板兜底）。</summary>
    internal string BuildResultsPlainText() =>
        ResultsHtml.BuildPlainText(_output?.Results.ToArray() ?? []);

    /// <summary>导出当前结果为一份独立 HTML 文件（内容来自块模型，不依赖屏幕上的控件）。</summary>
    internal async Task ExportResultsHtmlAsync()
    {
        if (_output is null || _output.Results.Count == 0)
        {
            return;
        }

        try
        {
            var top = TopLevel.GetTopLevel(this);
            if (top is null)
            {
                return;
            }

            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Loc?["Results.ExportHtml"] ?? "导出结果 HTML",
                SuggestedFileName = "results.html",
                DefaultExtension = "html",
                FileTypeChoices =
                [
                    new FilePickerFileType(Loc?["Results.FileTypeHtmlArc"] ?? "HTML 文件") { Patterns = ["*.html"] },
                    new FilePickerFileType(Loc?["Grid.FileTypeAll"] ?? "所有文件") { Patterns = ["*"] },
                ],
            }).ConfigureAwait(true);

            if (file is null)
            {
                return;
            }

            var target = file.TryGetLocalPath();
            if (string.IsNullOrEmpty(target))
            {
                _output.GridStatusText = Loc?["Results.ExportChartSvg.NoLocalPath"]
                    ?? "该位置不支持直接写文件，请选择本地文件夹。";
                return;
            }

            // 不写 BOM：文档头已声明 utf-8。
            File.WriteAllText(target, BuildResultsHtml(), new UTF8Encoding(false));
            _output.GridStatusText = Loc?.Format("Results.HtmlExported", target) ?? $"已导出结果到 {target}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _output.GridStatusText = ex.Message;
        }
    }

    /// <summary>
    /// 把当前结果复制成富文本：<c>HTML Format</c> 给 Word/邮件，纯文本兜底给记事本。
    /// </summary>
    /// <remarks>
    /// 两件东西放同一个 <see cref="DataTransfer"/>：接收方按自己认得的格式挑，
    /// 不认 HTML 的位置（终端、某些聊天窗）就落回纯文本，不会贴出一片空。
    /// </remarks>
    internal async Task CopyResultsRichTextAsync()
    {
        if (_output is null || _output.Results.Count == 0)
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            return;
        }

        try
        {
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(BuildResultsPlainText()));
            transfer.Add(DataTransferItem.Create(
                DataFormat.CreateBytesPlatformFormat("HTML Format"),
                Encoding.UTF8.GetBytes(ClipboardHtml.WrapCfHtml(BuildResultsHtml()))));
            await clipboard.SetDataAsync(transfer).ConfigureAwait(true);
            _output.GridStatusText = Loc?["Results.CopiedRichText"] ?? "已把结果复制为富文本";
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            _output.GridStatusText = ex.Message;
        }
    }

    private async void OnExportResultsHtmlClick(object? sender, RoutedEventArgs e) =>
        await ExportResultsHtmlAsync().ConfigureAwait(true);

    private async void OnCopyResultsRichTextClick(object? sender, RoutedEventArgs e) =>
        await CopyResultsRichTextAsync().ConfigureAwait(true);

    private async void OnExportChartsClick(object? sender, RoutedEventArgs e) =>
        await ExportChartsAsync().ConfigureAwait(true);

    private async void OnExportChartsPngClick(object? sender, RoutedEventArgs e) =>
        await ExportChartsPngAsync().ConfigureAwait(true);
}
