using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Database;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

public partial class DatabaseManagerWindow : Window
{
    // 表操作命令：重连、刷新、切表、建表、改名、删表、编辑数据、关闭。都是 async void 事件处理器，内部各自兜底。
    private async void OnConnectionChanged(object? sender, SelectionChangedEventArgs e) =>
        await ReloadAsync().ConfigureAwait(true);

    private async void OnRefreshClick(object? sender, RoutedEventArgs e) =>
        await ReloadAsync().ConfigureAwait(true);

    private async void OnTableChanged(object? sender, SelectionChangedEventArgs e)
    {
        UpdateButtons();
        if (SelectedTable is { } table)
        {
            await LoadPreviewAsync(table).ConfigureAwait(true);
        }
        else
        {
            ClearPreview();
        }
    }

    private async void OnNewTableClick(object? sender, RoutedEventArgs e)
    {
        if (_tableData is null || _connectionString is null)
        {
            return;
        }

        var window = new CreateTableWindow(_tableData, _connectionString);
        if (await window.ShowDialog<bool>(this).ConfigureAwait(true))
        {
            await ReloadAsync().ConfigureAwait(true);
            if (window.CreatedTable is { } created)
            {
                SetStatus(L.Format("Schema.TableCreated", created));
            }
        }
    }

    private async void OnRenameTableClick(object? sender, RoutedEventArgs e)
    {
        if (_tableData is null || _connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var dialog = new InputDialog(
            L["Dialog.RenameTable.Title"],
            L["Dialog.RenameTable.Prompt"],
            table.Name);
        var name = await dialog.ShowDialog<string?>(this).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, table.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await _tableData.RenameTableAsync(_connectionString, table.Name, name.Trim()).ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(L.Format("Schema.TableRenamed", name.Trim()));
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Schema.TableOperationFailed", ex.Message), error: true);
        }
    }

    private async void OnDropTableClick(object? sender, RoutedEventArgs e)
    {
        if (_tableData is null || _connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var confirm = new ConfirmDialog(
            L["App.Title"],
            L.Format("Schema.ConfirmDropTable", table.Name),
            L["Schema.DropTable"]);
        if (await confirm.ShowDialog<bool>(this).ConfigureAwait(true) != true)
        {
            return;
        }

        try
        {
            await _tableData.DropTableAsync(_connectionString, table.Name).ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(L.Format("Schema.TableDropped", table.Name));
        }
        catch (Exception ex)
        {
            SetStatus(L.Format("Schema.TableOperationFailed", ex.Message), error: true);
        }
    }

    private async void OnEditDataClick(object? sender, RoutedEventArgs e)
    {
        if (_tableData is null || _connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var window = new TableDataWindow(_tableData, _connectionString, table.Name);
        await window.ShowDialog(this).ConfigureAwait(true);
        await ReloadAsync().ConfigureAwait(true);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
