using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Localization;

namespace LinqCode.UI.Dialogs;

public partial class DatabaseManagerDialog : Window
{
    // 加载：连库 → 取表 → 取预览 → 建 DataTable → 刷按钮。预览列定义与数据必须同片，否则列数会错位。
    /// <summary>换库或刷新：读表清单，再逐表补行数。</summary>
    private async Task ReloadAsync()
    {
        if (_busy)
        {
            return;
        }

        _tables.Clear();
        ClearPreview();
        _connectionString = null;

        if (SelectedConnection is not { } connection)
        {
            SetStatus(_localizer["Schema.NoConnection"]);
            UpdateButtons();
            return;
        }

        if (!string.Equals(connection.DriverId, _service.DriverId, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus(_localizer["Schema.SqliteOnly"]);
            UpdateButtons();
            return;
        }

        // 文件不存在的连接不能碰：SQLite 打开不存在的路径会静默建一个空库。
        if (ConnectionSource.IsMissing(connection))
        {
            SetStatus(_localizer.Format("Schema.MissingFile", connection.Name), error: true);
            UpdateButtons();
            return;
        }

        _busy = true;
        UpdateButtons();
        try
        {
            var connectionString = await _resolveConnectionString(connection, CancellationToken.None)
                .ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                SetStatus(_localizer["Schema.ConnectionRequired"], error: true);
                return;
            }

            _connectionString = connectionString;
            var schemas = await _service.GetTablesAsync(connectionString, CancellationToken.None)
                .ConfigureAwait(true);
            foreach (var schema in schemas)
            {
                _tables.Add(new TableEntry(schema, _localizer));
            }

            TablesEmptyText.Text = _localizer["Schema.NoTables"];
            TablesEmptyText.Visibility = _tables.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SetStatus(_localizer.Format("Schema.TableCount", _tables.Count));

            // 行数单独查：GetTablesAsync 只回结构，拿不到 COUNT(*)。
            foreach (var item in _tables.ToArray())
            {
                try
                {
                    var page = await _service.LoadRowsAsync(
                        connectionString,
                        item.Name,
                        0,
                        1,
                        CancellationToken.None).ConfigureAwait(true);
                    item.SetRowCount(page.TotalCount);
                }
                catch (Exception ex)
                {
                    // 单张表读不出来不该让整个清单失败（视图可能依赖别的对象）。
                    item.SetRowCount(0);
                    SetStatus(_localizer.Format("Schema.TableRowsFailed", item.Name, ex.Message), error: true);
                }
            }

            if (_tables.Count > 0)
            {
                // 右键「表管理」直达那张表；找不到（表刚被删掉）就回落到第一张。
                TableList.SelectedItem = _initialTable is { } wanted
                    ? _tables.FirstOrDefault(item => string.Equals(item.Name, wanted, StringComparison.Ordinal))
                        ?? _tables[0]
                    : _tables[0];
            }
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Schema.Error", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private async Task LoadPreviewAsync(TableEntry table)
    {
        if (_connectionString is null)
        {
            return;
        }

        try
        {
            var page = await _service.LoadRowsAsync(_connectionString, table.Name, 0, PreviewRows, CancellationToken.None)
                .ConfigureAwait(true);
            BuildPreview(table.Schema);
            SetStatus(_localizer.Format("Schema.PreviewCount", table.Name, page.Rows.Count, page.TotalCount));
        }
        catch (Exception ex)
        {
            ClearPreview();
            SetStatus(_localizer.Format("Schema.Error", ex.Message), error: true);
        }
    }

    /// <summary>预览只读：DataTable 直接喂给 DataView，不引入可编辑状态。</summary>
    private void BuildPreview(TableSchemaInfo schema)
    {
        var table = new DataTable(schema.Name) { Locale = CultureInfo.InvariantCulture };
        foreach (var column in schema.Columns)
        {
            table.Columns.Add(column.Name, typeof(object));
        }

        PreviewGrid.Columns.Clear();
        foreach (var column in schema.Columns)
        {
            PreviewGrid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Name,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 80,
                IsReadOnly = true,
                Binding = new Binding($"[{EscapePath(column.Name)}]")
                {
                    Mode = BindingMode.OneWay,
                    Converter = TableValueConverter.Instance,
                },
            });
        }

        PreviewGrid.ItemsSource = table.DefaultView;
        PreviewEmptyText.Visibility = Visibility.Collapsed;
    }

    private void ClearPreview()
    {
        PreviewGrid.ItemsSource = null;
        PreviewGrid.Columns.Clear();
        PreviewEmptyText.Text = _localizer["Schema.PreviewHint"];
        PreviewEmptyText.Visibility = Visibility.Visible;
    }

    private void UpdateButtons()
    {
        var usable = _connectionString is not null && !_busy;
        var table = SelectedTable;
        NewTableButton.IsEnabled = usable;
        EditDataButton.IsEnabled = usable && table is not null;
        RenameTableButton.IsEnabled = usable && table is { IsEditable: true };
        DropTableButton.IsEnabled = usable && table is { IsEditable: true };
    }
}
