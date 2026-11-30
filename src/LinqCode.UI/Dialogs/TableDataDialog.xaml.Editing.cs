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
        }

        foreach (var row in modified)
        {
            await _service.UpdateRowAsync(
                _connectionString,
                _tableName,
                KeyOf(row, DataRowVersion.Current),
                ValuesOf(row, schema)).ConfigureAwait(true);
        }

        foreach (var row in added)
        {
            await _service.InsertRowAsync(
                _connectionString,
                _tableName,
                ValuesOf(row, schema)).ConfigureAwait(true);
        }
    }

    private object KeyOf(DataRow row, DataRowVersion version)
    {
        var key = row[KeyColumn, version];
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