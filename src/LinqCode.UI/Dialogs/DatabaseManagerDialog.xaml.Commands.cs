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
    // 命令：切连接、刷新、切表、建表、改名、删表、编辑数据、关闭。
    private async void OnConnectionChanged(object sender, SelectionChangedEventArgs e) =>
        await ReloadAsync().ConfigureAwait(true);

    private async void OnRefreshClick(object sender, RoutedEventArgs e) =>
        await ReloadAsync().ConfigureAwait(true);

    private async void OnTableChanged(object sender, SelectionChangedEventArgs e)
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

    private async void OnNewTableClick(object sender, RoutedEventArgs e)
    {
        if (_connectionString is null)
        {
            return;
        }

        var dialog = new CreateTableDialog(_service, _connectionString, _localizer)
        {
            Owner = this,
        };
        if (dialog.ShowDialog() == true)
        {
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(_localizer.Format("Schema.TableCreated", dialog.CreatedTable));
        }
    }

    private async void OnRenameTableClick(object sender, RoutedEventArgs e)
    {
        if (_connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var dialog = new RenameDialog(
            table.Name,
            _localizer["Dialog.RenameTable.Title"],
            _localizer["Dialog.RenameTable.Prompt"])
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true ||
            string.Equals(dialog.NewName, table.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await _service.RenameTableAsync(_connectionString, table.Name, dialog.NewName, CancellationToken.None)
                .ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(_localizer.Format("Schema.TableRenamed", dialog.NewName));
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Schema.TableOperationFailed", ex.Message), error: true);
        }
    }

    private async void OnDropTableClick(object sender, RoutedEventArgs e)
    {
        if (_connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        if (MessageBox.Show(
                _localizer.Format("Schema.ConfirmDropTable", table.Name),
                _localizer["App.Title"],
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            await _service.DropTableAsync(_connectionString, table.Name, CancellationToken.None)
                .ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            SetStatus(_localizer.Format("Schema.TableDropped", table.Name));
        }
        catch (Exception ex)
        {
            SetStatus(_localizer.Format("Schema.TableOperationFailed", ex.Message), error: true);
        }
    }

    private async void OnEditDataClick(object sender, RoutedEventArgs e)
    {
        if (_connectionString is null || SelectedTable is not { } table)
        {
            return;
        }

        var dialog = new TableDataDialog(_service, _connectionString, table.Name, _localizer)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        await ReloadAsync().ConfigureAwait(true);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
