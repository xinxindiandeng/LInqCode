using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    private async void OnNewDatabaseClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is { } shell)
        {
            await shell.Database.CreateDatabaseAsync(this).ConfigureAwait(true);
        }
    }

    private async void OnOpenDatabaseClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is { } shell)
        {
            await shell.Database.OpenDatabaseAsync(this).ConfigureAwait(true);
        }
    }

    private async void OnNewTableClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is { } shell)
        {
            await shell.Database.CreateTableAsync(this).ConfigureAwait(true);
        }
    }

    private async void OnOpenDatabaseManagerClick(object? sender, RoutedEventArgs e)
    {
        if (_shell is { } shell)
        {
            await shell.Database.OpenManagerAsync(this).ConfigureAwait(true);
        }
    }

    private void OnManageConnectionsClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Connections is not { } connections)
        {
            return;
        }

        new ConnectionsDialog(connections, _shell.Schema).ShowDialog(this);
    }

    private async void OnAddConnectionClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Connections is not { } connections)
        {
            return;
        }

        var dialog = new ConnectionDialog(connections);
        if (await dialog.ShowDialog<bool?>(this).ConfigureAwait(true) == true)
        {
            _shell.RefreshSchema();
        }
    }

    private async void OnEditConnectionClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Connections is not { } connections)
        {
            return;
        }

        var connection = _shell.Documents.ActiveDocument?.Connection;
        if (connection is null)
        {
            ShowError(ArcLocalizationHub.Current?["Schema.NoConnectionSelected"]
                ?? "当前标签没有选择连接。请先在工具栏连接下拉里选一个，或使用「连接管理」。");
            return;
        }

        var dialog = new ConnectionDialog(connections, connection);
        if (await dialog.ShowDialog<bool?>(this).ConfigureAwait(true) == true)
        {
            _shell.RefreshSchema();
        }
    }

    private async void OnDeleteConnectionClick(object? sender, RoutedEventArgs e)
    {
        if (_shell?.Connections is not { } connections)
        {
            return;
        }

        var connection = _shell.Documents.ActiveDocument?.Connection;
        if (connection is null)
        {
            ShowError(ArcLocalizationHub.Current?["Schema.NoConnectionForDelete"]
                ?? "当前标签没有选择连接，无法删除。请使用「连接管理」选择要删除的连接。");
            return;
        }

        var localizer = ArcLocalizationHub.Current;
        var confirm = new ConfirmDialog(
            localizer?["Schema.DeleteConnection"] ?? "删除连接",
            localizer?.Format("Schema.DeleteConnectionNote", connection.Name)
                ?? $"删除连接“{connection.Name}”？密码引用也会一并移除。",
            localizer?["Schema.DeleteConnection"] ?? "删除");
        if (!await confirm.ShowDialog<bool>(this).ConfigureAwait(true))
        {
            return;
        }

        await connections.DeleteAsync(connection).ConfigureAwait(true);
        foreach (var document in _shell.Documents.Documents)
        {
            if (ReferenceEquals(document.Connection, connection))
            {
                document.Connection = null;
            }
        }

        _shell.RefreshSchema();
    }

    private void OnRefreshSchemaClick(object? sender, RoutedEventArgs e) => _shell?.RefreshSchema();

}
