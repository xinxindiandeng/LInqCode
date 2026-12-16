using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Database;
using LinqCode.Localization;

namespace LinqCode.UI.Dialogs;

public partial class TableDataDialog : Window
{
    // 分页：取一页 → 建 DataTable → 刷页脚与按钮；上一页/下一页只是偏移不同。列定义与数据必须同片。
    private async Task ReloadAsync(int offset)
    {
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
            BuildTable(schema, page);
            UpdateChrome();
            SetStatus(string.Format(
                CultureInfo.InvariantCulture,
                _localizer["Grid.PageOfTotal"],
                _total == 0 ? 0 : _offset + 1,
                _offset + page.Rows.Count,
                _total));
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Dialog.TableData.LoadFailed", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateChrome();
        }
    }

    private void BuildTable(TableSchemaInfo schema, TablePage page)
    {
        var table = new DataTable(_tableName) { Locale = CultureInfo.InvariantCulture };
        foreach (var column in schema.Columns)
        {
            table.Columns.Add(column.Name, typeof(object));
        }

        // 行标识不进表格列；放在隐藏列里随行移动到保存阶段。
        _keyColumn = ResolveKeyColumn(schema.Columns.Select(column => column.Name));
        table.Columns.Add(_keyColumn, typeof(object));

        foreach (var row in page.Rows)
        {
            var values = new object?[schema.Columns.Count + 1];
            for (var index = 0; index < schema.Columns.Count; index++)
            {
                values[index] = row.Values[index] ?? DBNull.Value;
            }

            values[^1] = row.Key ?? DBNull.Value;
            table.Rows.Add(values);
        }

        table.AcceptChanges();
        _table = table;
        Grid.ItemsSource = table.DefaultView;
        Grid.IsReadOnly = !schema.IsEditable;

        Grid.Columns.Clear();
        foreach (var column in schema.Columns)
        {
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Name,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                IsReadOnly = !schema.IsEditable ||
                    column.DataType.Contains("BLOB", StringComparison.OrdinalIgnoreCase),
                Binding = new Binding($"[{EscapePath(column.Name)}]")
                {
                    Mode = BindingMode.TwoWay,
                    Converter = TableValueConverter.Instance,
                },
            });
        }
    }

    private void UpdateChrome()
    {
        var editable = _schema?.IsEditable == true && !_busy;
        ReadOnlyHint.Visibility = _schema?.IsEditable == false ? Visibility.Visible : Visibility.Collapsed;
        AddRowButton.IsEnabled = editable;
        DeleteRowButton.IsEnabled = editable;
        SaveButton.IsEnabled = editable;
        RefreshButton.IsEnabled = !_busy;
        PreviousButton.IsEnabled = !_busy && _offset > 0;
        NextButton.IsEnabled = !_busy && _offset + PageSize < _total;

        var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
        PageText.Text = _localizer.Format("Dialog.TableData.PageIndex", _offset / PageSize + 1, pages);
        EmptyText.Visibility = _table is { Rows.Count: 0 } ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetBusy(bool busy)
    {
        Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        if (_busy || !ConfirmDiscard())
        {
            return;
        }

        await ReloadAsync(_offset);
    }

    private async void OnPreviousClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _offset == 0 || !ConfirmDiscard())
        {
            return;
        }

        await ReloadAsync(Math.Max(0, _offset - PageSize));
    }

    private async void OnNextClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _offset + PageSize >= _total || !ConfirmDiscard())
        {
            return;
        }

        await ReloadAsync(_offset + PageSize);
    }
}