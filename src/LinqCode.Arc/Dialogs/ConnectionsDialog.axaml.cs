using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>连接列表：新增、编辑、删除、测试；关闭后由 Schema 树自行重建。</summary>
public partial class ConnectionsDialog : Window
{
    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    private readonly ArcConnectionService? _service;
    private readonly ArcSchemaService? _schema;

    public ConnectionsDialog()
    {
        InitializeComponent();
    }

    public ConnectionsDialog(ArcConnectionService service, ArcSchemaService? schema = null)
        : this()
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _schema = schema;
        ConnectionList.ItemsSource = service.Connections;
        ConnectionList.SelectedItem = service.Connections.FirstOrDefault();
        StatusText.Text = Loc?.Format("Schema.ConnectionCountHint", service.Connections.Count)
            ?? $"{service.Connections.Count}";
    }

    private async void OnAddClick(object? sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        var dialog = new ConnectionDialog(_service);
        if (await dialog.ShowDialog<bool?>(this).ConfigureAwait(true) != true ||
            dialog.Saved is null)
        {
            return;
        }

        Select(dialog.Saved);
        _schema?.Invalidate();
        StatusText.Text = Loc?.Format("Schema.ConnectionSaved", dialog.Saved.Name) ?? dialog.Saved.Name;
    }

    private async void OnEditClick(object? sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        if (ConnectionList.SelectedItem is not ArcConnection connection)
        {
            StatusText.Text = Loc?["Schema.SelectConnection"] ?? "Select a connection first.";
            return;
        }

        var dialog = new ConnectionDialog(_service, connection);
        if (await dialog.ShowDialog<bool?>(this).ConfigureAwait(true) != true ||
            dialog.Saved is null)
        {
            return;
        }

        _schema?.Invalidate(connection.Id);
        StatusText.Text = Loc?.Format("Schema.ConnectionUpdated", dialog.Saved.Name) ?? dialog.Saved.Name;
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        if (ConnectionList.SelectedItem is not ArcConnection connection)
        {
            StatusText.Text = Loc?["Schema.SelectConnection"] ?? "Select a connection first.";
            return;
        }

        var confirm = new ConfirmDialog(
            Loc?["App.Title"] ?? "LinqCode",
            Loc?.Format("Schema.ConfirmDelete", connection.Name) ?? connection.Name,
            Loc?["Schema.DeleteConnection"] ?? "Delete");
        if (await confirm.ShowDialog<bool>(this).ConfigureAwait(true) != true)
        {
            return;
        }

        await _service.DeleteAsync(connection).ConfigureAwait(true);
        _schema?.Invalidate(connection.Id);
        StatusText.Text = Loc?.Format("Schema.ConnectionDeleted", connection.Name) ?? connection.Name;
    }

    private async void OnTestClick(object? sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        if (ConnectionList.SelectedItem is not ArcConnection connection)
        {
            StatusText.Text = Loc?["Schema.SelectConnection"] ?? "Select a connection first.";
            return;
        }

        StatusText.Text = Loc?.Format("Schema.TestingConnection", connection.Name) ?? connection.Name;
        var result = await _service.TestAsync(connection.Info).ConfigureAwait(true);
        StatusText.Text = Loc?.Format("Schema.TestResult", connection.Name, result.Message)
            ?? result.Message;
    }

    /// <summary>批量移除数据源文件已不存在的 SQLite 连接（验收残留、已删的临时库）。</summary>
    private async void OnPruneClick(object? sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        var removed = await _service.PruneUnreachableAsync().ConfigureAwait(true);
        _schema?.Invalidate();
        foreach (var connection in _service.Connections)
        {
            connection.RefreshStatus();
        }

        StatusText.Text = removed == 0
            ? Loc?["Schema.PruneNone"] ?? "No broken connections."
            : Loc?.Format("Schema.PruneResult", removed) ?? $"{removed}";
    }

    private void Select(ConnectionInfo info)
    {
        if (_service is null)
        {
            return;
        }

        ConnectionList.SelectedItem = _service.Find(info.Id) ??
            _service.Connections.FirstOrDefault(connection => connection.Name == info.Name);
    }
}
