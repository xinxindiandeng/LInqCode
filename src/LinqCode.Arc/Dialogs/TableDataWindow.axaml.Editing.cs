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
    // 编辑：加行、删行、保存。保存顺序是「先删后改后插」，RequireKey 给出定位主键。
    private void OnAddRowClick(object? sender, RoutedEventArgs e)
    {
        if (_schema is null || _busy || !_schema.IsEditable)
        {
            return;
        }

        var row = new TableRowModel(new object?[_schema.Columns.Count], null, TableRowState.Added);
        _rows.Add(row);
        RowsGrid.SelectedItem = row;
        RowsGrid.ScrollIntoView(row, RowsGrid.Columns.FirstOrDefault());
        RowsGrid.CurrentColumn = RowsGrid.Columns.FirstOrDefault();
        RowsGrid.BeginEdit();
        UpdateChrome();
    }

    private async void OnDeleteRowClick(object? sender, RoutedEventArgs e)
    {
        if (_busy || !_schema?.IsEditable == true || RowsGrid.SelectedItem is not TableRowModel row)
        {
            return;
        }

        var confirm = new ConfirmDialog(
            L["App.Title"],
            L["Dialog.TableData.DeleteRowPrompt"],
            L["Dialog.TableData.DeleteRow"]);
        if (await confirm.ShowDialog<bool>(this).ConfigureAwait(true) != true)
        {
            return;
        }

        if (row.State == TableRowState.Added)
        {
            _rows.Remove(row);
        }
        else
        {
            _deleted.Add(row);
            _rows.Remove(row);
        }

        UpdateChrome();
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_schema is null || _busy || !_schema.IsEditable)
        {
            return;
        }

        RowsGrid.CommitEdit();
        var modified = _rows.Where(row => row.State == TableRowState.Modified).ToArray();
        var added = _rows.Where(row => row.State == TableRowState.Added).ToArray();
        var deleted = _deleted.ToArray();
        if (modified.Length == 0 && added.Length == 0 && deleted.Length == 0)
        {
            SetStatus(L["Schema.RowsSaved"]);
            return;
        }

        _busy = true;
        SetBusy(true);
        try
        {
            foreach (var row in deleted)
            {
                await _service.DeleteRowAsync(_connectionString, _tableName, RequireKey(row))
                    .ConfigureAwait(true);
            }

            foreach (var row in modified)
            {
                await _service.UpdateRowAsync(_connectionString, _tableName, RequireKey(row), row.Snapshot())
                    .ConfigureAwait(true);
            }

            foreach (var row in added)
            {
                await _service.InsertRowAsync(_connectionString, _tableName, row.Snapshot())
                    .ConfigureAwait(true);
            }

            _busy = false;
            SetBusy(false);
            await ReloadAsync(_offset).ConfigureAwait(true);
            SetStatus(L["Schema.RowsSaved"]);
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Dialog.TableData.SaveFailed", ex.Message), error: true);
        }
        finally
        {
            _busy = false;
            SetBusy(false);
            UpdateChrome();
        }
    }

    private object RequireKey(TableRowModel row) =>
        row.Key ?? throw new InvalidOperationException(L["Dialog.TableData.KeyRequired"]);
}