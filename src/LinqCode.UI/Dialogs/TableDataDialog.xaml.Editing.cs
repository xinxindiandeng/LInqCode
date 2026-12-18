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
    // 编辑：加行/删行/保存。保存顺序是「先删后改后插」，KeyOf 与 ValuesOf 给出定位与取值口径。
    private async void OnAddRowClick(object sender, RoutedEventArgs e)
    {
        if (_table is null || _busy)
        {
            return;
        }

        var row = _table.NewRow();
        foreach (DataColumn column in _table.Columns)
        {
            row[column] = DBNull.Value;
        }

        _table.Rows.Add(row);
        if (_table.DefaultView.Cast<DataRowView>().LastOrDefault() is { } added)
        {
            Grid.SelectedItem = added;
            Grid.ScrollIntoView(added);
            Grid.CurrentCell = new DataGridCellInfo(added, Grid.Columns[0]);
            Grid.BeginEdit();
        }

        UpdateChrome();
    }

    private void OnDeleteRowClick(object sender, RoutedEventArgs e)
    {
        if (_table is null || _busy || Grid.SelectedItems.Count == 0)
        {
            return;
        }

        if (MessageBox.Show(
                _localizer["Dialog.TableData.DeleteRowPrompt"],
                _localizer["App.Title"],
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        foreach (var row in Grid.SelectedItems.OfType<DataRowView>().ToArray())
        {
            _table.Rows.Remove(row.Row);
        }

        UpdateChrome();
    }

    // 单元格快捷值：NULL / 换行 / GUID。与参考实现一样直接写进当前单元格，行标记为已修改。
    private void OnInsertNullClick(object sender, RoutedEventArgs e) => FillCurrentCell(InsertKind.Null);

    private void OnInsertNewLineClick(object sender, RoutedEventArgs e) => FillCurrentCell(InsertKind.NewLine);

    private void OnInsertGuidClick(object sender, RoutedEventArgs e) => FillCurrentCell(InsertKind.Guid);

    private enum InsertKind
    {
        Null,
        NewLine,
        Guid,
    }

    private void FillCurrentCell(InsertKind kind)
    {
        if (_table is null || _busy || _schema?.IsEditable != true || Grid.SelectedItem is not DataRowView view)
        {
            return;
        }

        var index = Grid.CurrentCell.Column is { } column ? Grid.Columns.IndexOf(column) : -1;
        if (index < 0 || index >= _schema.Columns.Count)
        {
            return;
        }

        if (kind == InsertKind.Null)
        {
            if (!_schema.Columns[index].IsNullable)
            {
                SetStatus(_localizer["Grid.InsertNullNotAllowed"], error: true);
                return;
            }

            view.Row[index] = DBNull.Value;
            return;
        }

        var text = view.Row[index] is DBNull ? string.Empty : view.Row[index]?.ToString() ?? string.Empty;
        view.Row[index] = kind == InsertKind.NewLine ? text + "\n" : Guid.NewGuid().ToString();
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_table is null || _schema is null || _busy)
        {
            return;
        }

        Grid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_table.GetChanges() is null)
        {
            SetStatus(_localizer["Schema.RowsSaved"]);
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            await SaveChangesAsync(_table, _schema).ConfigureAwait(true);
            await ReloadAsync(_offset).ConfigureAwait(true);
            SetStatus(_localizer["Schema.RowsSaved"]);
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Dialog.TableData.SaveFailed", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateChrome();
        }
    }

    private async Task SaveChangesAsync(DataTable table, TableSchemaInfo schema)
    {
        var deleted = table.Rows.Cast<DataRow>().Where(row => row.RowState == DataRowState.Deleted).ToArray();
        var modified = table.Rows.Cast<DataRow>().Where(row => row.RowState == DataRowState.Modified).ToArray();
        var added = table.Rows.Cast<DataRow>().Where(row => row.RowState == DataRowState.Added).ToArray();

        foreach (var row in deleted)
        {
            await _service.DeleteRowAsync(
                _connectionString,
                _tableName,
                KeyOf(row, DataRowVersion.Original)).ConfigureAwait(true);
            row.AcceptChanges();
        }

        foreach (var row in modified)
        {
            await _service.UpdateRowAsync(
                _connectionString,
                _tableName,
                KeyOf(row, DataRowVersion.Current),
                ValuesOf(row, schema)).ConfigureAwait(true);
            AcceptUpdated(row, schema);
        }

        foreach (var row in added)
        {
            await _service.InsertRowAsync(
                _connectionString,
                _tableName,
                ValuesOf(row, schema)).ConfigureAwait(true);
            // 新行的隐藏定位键由数据库生成；先移出表格，重试时不会重复插入。
            row.Delete();
            row.AcceptChanges();
        }
    }

    /// <summary>
    /// 更新主键列后，WITHOUT ROWID 表的隐藏定位键要同步成新主键；
    /// 自增主键和 rowid 表的定位键不是主键列本身，保持原值。
    /// </summary>
    private void AcceptUpdated(DataRow row, TableSchemaInfo schema)
    {
        var primaryKeys = schema.Columns.Where(column => column.IsPrimaryKey).ToArray();
        if (primaryKeys.Length == 1 && !primaryKeys[0].IsAutoIncrement)
        {
            var pkIndex = Array.IndexOf(schema.Columns.ToArray(), primaryKeys[0]);
            if (pkIndex >= 0 && Equals(row[_keyColumn, DataRowVersion.Original], row[pkIndex, DataRowVersion.Original]))
            {
                row[_keyColumn] = row[pkIndex, DataRowVersion.Current];
            }
        }

        row.AcceptChanges();
    }

    private object KeyOf(DataRow row, DataRowVersion version)
    {
        var key = row[_keyColumn, version];
        return key is null or DBNull
            ? throw new InvalidOperationException(_localizer["Dialog.TableData.KeyRequired"])
            : key;
    }

    private static object?[] ValuesOf(DataRow row, TableSchemaInfo schema)
    {
        var values = new object?[schema.Columns.Count];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = row[index] is DBNull ? null : row[index];
        }

        return values;
    }
}