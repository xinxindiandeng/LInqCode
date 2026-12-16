using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Localization;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

public partial class TableDataWindow : Window
{
    // 分页：按偏移取一页、按 schema 建列、刷新页脚与按钮、上一页/下一页。
    private async Task ReloadAsync(int offset)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            var schema = await _service.GetTableAsync(_connectionString, _tableName).ConfigureAwait(true);
            var page = await _service.LoadRowsAsync(_connectionString, _tableName, offset, PageSize)
                .ConfigureAwait(true);

            _schema = schema;
            _offset = page.Offset;
            _total = page.TotalCount;
            if (_total == 0 && _offset > 0)
            {
                _busy = false;
                SetBusy(false);
                await ReloadAsync(0).ConfigureAwait(true);
                return;
            }

            _deleted.Clear();
            _rows.ReplaceAll(page.Rows.Select(row => new TableRowModel(row.Values, row.Key)).ToArray());

            BuildColumns(schema);
            RowsGrid.IsReadOnly = !schema.IsEditable;
            ReadOnlyHint.IsVisible = !schema.IsEditable;
            SetStatus(L.Format(
                "Grid.PageOfTotal",
                _total == 0 ? 0 : _offset + 1,
                _offset + page.Rows.Count,
                _total));
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Dialog.TableData.LoadFailed", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateChrome();
        }
    }

    private void BuildColumns(TableSchemaInfo schema)
    {
        RowsGrid.Columns.Clear();
        for (var index = 0; index < schema.Columns.Count; index++)
        {
            var column = schema.Columns[index];
            RowsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Name,
                // 列是运行时才加的，星号列在这里不会重新均分（实测首列吞掉剩余宽度、后两列卡在
                // MinWidth，最右列被裁）；改为按对话框当前宽度显式均分，窗口变化时再算一遍。
                Width = new DataGridLength(120),
                MinWidth = 96,
                IsReadOnly = !schema.IsEditable ||
                    column.DataType.Contains("BLOB", StringComparison.OrdinalIgnoreCase),
                Binding = new Binding($"[{index}]")
                {
                    Mode = BindingMode.TwoWay,
                    Converter = TableValueConverter.Instance,
                },
            });
        }

        ApplyColumnWidths();
        EmptyText.Text = L["Grid.NoData"];
        EmptyText.IsVisible = _rows.Count == 0;
    }

    private void ApplyColumnWidths()
    {
        var count = RowsGrid.Columns.Count;
        var available = RowsGrid.Bounds.Width;
        if (count == 0 || available <= 0)
        {
            return;
        }

        // 留 16px 给纵向滚动条：否则列宽合计刚好顶到边界，出现滚动条后反而多出横向滚动。
        var width = Math.Max(120, Math.Floor((available - 16) / count));
        foreach (var column in RowsGrid.Columns)
        {
            column.Width = new DataGridLength(width);
        }
    }

    private void UpdateChrome()
    {
        var editable = _schema?.IsEditable == true && !_busy;
        AddRowButton.IsEnabled = editable;
        DeleteRowButton.IsEnabled = editable;
        SaveButton.IsEnabled = editable;
        PreviousButton.IsEnabled = !_busy && _offset > 0;
        NextButton.IsEnabled = !_busy && _offset + PageSize < _total;
        EmptyText.IsVisible = _rows.Count == 0;

        var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
        PageText.Text = L.Format("Dialog.TableData.PageIndex", _offset / PageSize + 1, pages);
    }

    private void SetBusy(bool busy) =>
        Cursor = new Cursor(busy ? StandardCursorType.Wait : StandardCursorType.Arrow);

    private async void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || !await ConfirmDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        await ReloadAsync(_offset).ConfigureAwait(true);
    }

    private async void OnPreviousClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _offset <= 0 || !await ConfirmDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        await ReloadAsync(Math.Max(0, _offset - PageSize)).ConfigureAwait(true);
    }

    private async void OnNextClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || _offset + PageSize >= _total || !await ConfirmDiscardAsync().ConfigureAwait(true))
        {
            return;
        }

        await ReloadAsync(_offset + PageSize).ConfigureAwait(true);
    }
}