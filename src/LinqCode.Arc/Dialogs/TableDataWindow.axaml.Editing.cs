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
        if (_busy || _schema?.IsEditable != true || RowsGrid.SelectedItem is not TableRowModel row)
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

    // 单元格快捷值：NULL / 换行 / GUID。与 WPF 端同语义，直接写当前单元格。
    private void OnInsertNullClick(object? sender, RoutedEventArgs e) => FillCurrentCell(InsertKind.Null);

    private void OnInsertNewLineClick(object? sender, RoutedEventArgs e) => FillCurrentCell(InsertKind.NewLine);

    private void OnInsertGuidClick(object? sender, RoutedEventArgs e) => FillCurrentCell(InsertKind.Guid);

    private enum InsertKind
    {
        Null,
        NewLine,
        Guid,
    }

    private void FillCurrentCell(InsertKind kind)
    {
        if (_busy || _schema?.IsEditable != true || RowsGrid.SelectedItem is not TableRowModel row)
        {
            return;
        }

        var index = RowsGrid.CurrentColumn is { } column ? RowsGrid.Columns.IndexOf(column) : -1;
        if (index < 0 || index >= _schema.Columns.Count || index >= row.Count)
        {
            return;
        }

        if (kind == InsertKind.Null)
        {
            if (!_schema.Columns[index].IsNullable)
            {
                SetStatus(L["Grid.InsertNullNotAllowed"], error: true);
                return;
            }

            row[index] = null;
            return;
        }

        var text = row[index] is null or DBNull ? string.Empty : row[index]?.ToString() ?? string.Empty;
        row[index] = kind == InsertKind.NewLine ? text + "\n" : Guid.NewGuid().ToString();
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
                _deleted.Remove(row);
            }

            foreach (var row in modified)
            {
                var key = RequireKey(row);
                await _service.UpdateRowAsync(_connectionString, _tableName, key, row.Snapshot())
                    .ConfigureAwait(true);
                row.AcceptChanges(UpdatedKey(row, key));
            }

            foreach (var row in added)
            {
                await _service.InsertRowAsync(_connectionString, _tableName, row.Snapshot())
                    .ConfigureAwait(true);
                // 新增行的定位键由数据库生成，界面上拿不到；先移出列表，全部成功后统一重载。
                _rows.Remove(row);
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

    /// <summary>
    /// 更新主键列后，WITHOUT ROWID 表的定位键就是主键值，要跟着换成新值；
    /// rowid 表的键仍是 rowid，自增整数主键也保持 rowid，避免把定位键改成非 rowid 值。
    /// </summary>
    private object? UpdatedKey(TableRowModel row, object oldKey)
    {
        if (_schema is null)
        {
            return null;
        }

        var primaryKeys = _schema.Columns.Where(column => column.IsPrimaryKey).ToArray();
        if (primaryKeys.Length != 1)
        {
            return null;
        }

        var pkIndex = Array.IndexOf(_schema.Columns.ToArray(), primaryKeys[0]);
        if (primaryKeys[0].IsAutoIncrement ||
            pkIndex < 0 ||
            pkIndex >= row.Count ||
            !Equals(oldKey, row.OriginalAt(pkIndex)))
        {
            return null;
        }

        return row[pkIndex];
    }
}