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
    private void OnPagerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GridPager.PageRows):
                // 换页不重建列：列是列的，行是行的，重建会让列宽和用户拖动过的位置全丢。
                ResultsGrid.ItemsSource = _output?.Pager.PageRows;
                break;
            case nameof(GridPager.Source):
                ResultsGrid.ItemsSource = _output?.Pager.PageRows;
                BuildColumns();
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// 按结果列建列。
    /// </summary>
    /// <remarks>
    /// 列宽跟着 WPF 版走：<b>行数 ≤200 用 Auto（按内容量）</b>，否则固定 140 —— 大结果集里
    /// 每列都去量一遍内容会把首次显示拖成几秒。服务层的 <c>GridColumn.Width</c> 是给
    /// HTML 表格那条路估算的（最小 48），直接拿来当 DataGrid 列宽会把「序号」这类
    /// 两个汉字的表头截成「序」（Fluent 表头自带左右内边距），截图里一眼就能看出来。
    /// <para>
    /// 单元格用 <see cref="FuncDataTemplate{T}"/> 而不是绑定表达式：行是「字符串数组」，
    /// 绑定路径要写成索引器（<c>[0]</c>），既依赖控件的路径解析又难排错；闭包捕获列号最直接。
    /// </para>
    /// </remarks>
    private void BuildColumns()
    {
        ResultsGrid.Columns.Clear();
        var grid = _output?.Pager.Source;
        if (grid is null)
        {
            return;
        }

        var width = _output!.Pager.TotalRows <= 200
            ? DataGridLength.Auto
            : new DataGridLength(140);

        for (var index = 0; index < grid.Columns.Count; index++)
        {
            var columnIndex = index;
            ResultsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = grid.Columns[index].Header,
                Tag = grid.Columns[index].Header,
                Width = width,
                MinWidth = 56,
                MaxWidth = 520,
                CanUserSort = true,
                CellTemplate = new FuncDataTemplate<GridRow>((row, _) =>
                {
                    var text = new TextBlock
                    {
                        Text = row is null ? string.Empty : GridText.CellText(row, columnIndex),
                        FontSize = 12,
                        Margin = new Thickness(8, 0),
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
                    };
                    ToolTip.SetTip(text, text.Text);
                    return text;
                }, supportsRecycling: true),
            });
        }
    }

    private void OnGridSorting(object? sender, DataGridColumnEventArgs e)
    {
        // 接管默认排序：让它排「全量行」，而不是排当前这一页的切片。
        e.Handled = true;
        if (_output is null || e.Column is null)
        {
            return;
        }

        // 列可拖动重排，DisplayIndex 是视觉位置而不是源列序号；必须回查源列再排序。
        var sourceIndex = ResultsGrid.Columns.IndexOf(e.Column);
        if (sourceIndex < 0)
        {
            return;
        }

        _output.Pager.SortBy(sourceIndex);
        ResultsGrid.ItemsSource = _output.Pager.PageRows;

        // 接管了默认排序，列头箭头也得自己维护：否则旧列的箭头留着、新列没有方向提示。
        // Avalonia 12 的列没有公开的 SortDirection，箭头画在表头文字上，原始标题存在 Tag 里。
        var title = e.Column.Tag as string ?? e.Column.Header?.ToString() ?? string.Empty;
        var arrow = _output.Pager.SortDescending ? " ▼" : " ▲";
        foreach (var column in ResultsGrid.Columns)
        {
            if (column.Tag is string baseTitle)
            {
                column.Header = baseTitle;
            }
        }

        e.Column.Header = title + arrow;

        var direction = Loc?[_output.Pager.SortDescending ? "Grid.SortDescending" : "Grid.SortAscending"]
            ?? (_output.Pager.SortDescending ? "降序" : "升序");
        _output.GridStatusText = Loc?.Format("Grid.SortedBy", title, direction)
            ?? $"按「{title}」{direction}排序（当前页）";
    }

    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            CopySelection();
            e.Handled = true;
        }
    }

    private void OnCopyClick(object? sender, RoutedEventArgs e) => CopySelection();

    /// <summary>复制选中行；没有选中就复制当前页（与 WPF 版一致）。</summary>
    private void CopySelection()
    {
        if (_output is null)
        {
            return;
        }

        var selected = ResultsGrid.SelectedItems?.OfType<GridRow>().ToArray();
        var rows = selected is { Length: > 0 } ? selected : null;
        var text = _output.Pager.ToTsv(rows);
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        new AvaloniaClipboardBackend().SetText(text);
        var count = rows?.Length ?? _output.Pager.PageRows.Count;
        _output.GridStatusText = Loc?.Format("Grid.CopiedRows", count) ?? $"已复制 {count} 行";
    }

    private async void OnExportCsvClick(object? sender, RoutedEventArgs e)
    {
        if (_output is null)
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
                Title = Loc?["Grid.ExportCsv"] ?? "导出 CSV",
                SuggestedFileName = "results.csv",
                DefaultExtension = "csv",
                FileTypeChoices =
                [
                    new FilePickerFileType(Loc?["Grid.FileTypeCsv"] ?? "CSV 文件") { Patterns = ["*.csv"] },
                    new FilePickerFileType(Loc?["Grid.FileTypeAll"] ?? "所有文件") { Patterns = ["*"] },
                ],
            }).ConfigureAwait(true);

            if (file is null)
            {
                return;
            }

            var selected = ResultsGrid.SelectedItems?.OfType<GridRow>().ToArray();
            var rows = selected is { Length: > 0 } ? selected : null;
            var csv = _output.Pager.ToCsv(rows);

            await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
            // UTF-8 带 BOM：Excel 直接双击打开才不会把中文读成乱码。
            await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            await writer.WriteAsync(csv).ConfigureAwait(true);
            await writer.FlushAsync().ConfigureAwait(true);

            var count = rows?.Length ?? _output.Pager.PageRows.Count;
            _output.GridStatusText = Loc?.Format("Grid.ExportedRows", count, file.Name)
                ?? $"已导出 {count} 行到 {file.Name}";
        }
#pragma warning disable CA1031 // 用户选了只读位置、磁盘满、格式不支持：都只该写一行提示。
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _output.GridStatusText = Loc?.Format("Grid.ExportFailed", ex.Message) ?? $"导出失败：{ex.Message}";
        }
    }
}
