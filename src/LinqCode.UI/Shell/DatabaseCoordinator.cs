using System.Collections.ObjectModel;
using System.Data.Common;
using System.Windows;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Schema;
using LinqCode.Localization;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Shell;

/// <summary>数据表维护需要的主视图能力。</summary>
internal interface IDatabaseHost
{
    ConnectionInfo? SelectedConnection { get; }

    /// <summary>全部连接；数据库管理窗口的库下拉列表用它。</summary>
    ObservableCollection<ConnectionInfo> Connections { get; }

    string StatusText { get; set; }

    void RefreshSchema();

    Task<QueryConnection> ResolveConnectionAsync(ConnectionInfo connection, CancellationToken cancellationToken);
}

internal sealed record DatabaseServices(
    ITableDataService? TableData,
    ILocalizer Localizer);

/// <summary>表数据的查看/编辑、建表/改名/删表；界面只拿抽象服务，不依赖具体驱动。</summary>
internal sealed class DatabaseCoordinator
{
    private readonly IDatabaseHost _host;
    private readonly DatabaseServices _services;

    public DatabaseCoordinator(IDatabaseHost host, DatabaseServices services)
    {
        _host = host;
        _services = services;
    }

    public bool IsAvailable => _services.TableData is not null;

    public async Task EditDataAsync(SchemaNode? node)
    {
        if (node is not { Kind: SchemaNodeKind.Table or SchemaNodeKind.View })
        {
            return;
        }

        if (await TryResolveAsync().ConfigureAwait(true) is not { } target)
        {
            return;
        }

        var dialog = new TableDataDialog(target.Service, target.ConnectionString, node.Name, _services.Localizer)
        {
            Owner = Application.Current?.MainWindow,
        };
        dialog.ShowDialog();
    }

    /// <summary>
    /// 打开数据库管理窗口：库下拉 + 表清单 + 数据预览 + 建表/改名/删表/改数据，都在一处。
    /// </summary>
    /// <param name="initialTable">右键「表管理」时要直达的表；普通打开为空。</param>
    public async Task OpenManagerAsync(SchemaNode? node, string? initialTable = null)
    {
        if (_services.TableData is not { } service)
        {
            _host.StatusText = _services.Localizer["Schema.TableOperationFailed"];
            return;
        }

        var initial = _host.SelectedConnection ?? _host.Connections.FirstOrDefault();
        if (initial is null)
        {
            _host.StatusText = _services.Localizer["Schema.ConnectionRequired"];
            return;
        }

        var dialog = new DatabaseManagerDialog(
            service,
            _services.Localizer,
            _host.Connections,
            initial,
            initialTable,
            ResolveConnectionStringAsync)
        {
            Owner = Application.Current?.MainWindow,
        };
        dialog.ShowDialog();
        _host.RefreshSchema();
    }

    private async Task<string?> ResolveConnectionStringAsync(
        ConnectionInfo connection,
        CancellationToken cancellationToken)
    {
        var resolved = await _host.ResolveConnectionAsync(connection, cancellationToken).ConfigureAwait(true);
        return BuildConnectionString(resolved);
    }

    public async Task CreateTableAsync()
    {
        if (await TryResolveAsync().ConfigureAwait(true) is not { } target)
        {
            return;
        }

        var dialog = new CreateTableDialog(target.Service, target.ConnectionString, _services.Localizer)
        {
            Owner = Application.Current?.MainWindow,
        };

        if (dialog.ShowDialog() == true)
        {
            _host.StatusText = _services.Localizer.Format("Schema.TableCreated", dialog.CreatedTable);
            _host.RefreshSchema();
        }
    }

    public async Task RenameTableAsync(SchemaNode? node)
    {
        if (node is not { Kind: SchemaNodeKind.Table })
        {
            return;
        }

        if (await TryResolveAsync().ConfigureAwait(true) is not { } target)
        {
            return;
        }

        var dialog = new RenameDialog(
            node.Name,
            _services.Localizer["Dialog.RenameTable.Title"],
            _services.Localizer["Dialog.RenameTable.Prompt"])
        {
            Owner = Application.Current?.MainWindow,
        };

        if (dialog.ShowDialog() != true ||
            string.Equals(dialog.NewName, node.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await target.Service.RenameTableAsync(target.ConnectionString, node.Name, dialog.NewName)
                .ConfigureAwait(true);
            _host.StatusText = _services.Localizer.Format("Schema.TableRenamed", dialog.NewName);
            _host.RefreshSchema();
        }
        catch (Exception ex)
        {
            _host.StatusText = _services.Localizer.Format("Schema.TableOperationFailed", ex.Message);
        }
    }

    public async Task DropTableAsync(SchemaNode? node)
    {
        if (node is not { Kind: SchemaNodeKind.Table })
        {
            return;
        }

        if (MessageBox.Show(
                _services.Localizer.Format("Schema.ConfirmDropTable", node.Name),
                _services.Localizer["App.Title"],
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        if (await TryResolveAsync().ConfigureAwait(true) is not { } target)
        {
            return;
        }

        try
        {
            await target.Service.DropTableAsync(target.ConnectionString, node.Name).ConfigureAwait(true);
            _host.StatusText = _services.Localizer.Format("Schema.TableDropped", node.Name);
            _host.RefreshSchema();
        }
        catch (Exception ex)
        {
            _host.StatusText = _services.Localizer.Format("Schema.TableOperationFailed", ex.Message);
        }
    }

    private async Task<(ITableDataService Service, string ConnectionString)?> TryResolveAsync()
    {
        if (_services.TableData is not { } service)
        {
            return null;
        }

        if (_host.SelectedConnection is not { } connection ||
            !string.Equals(connection.DriverId, service.DriverId, StringComparison.OrdinalIgnoreCase))
        {
            _host.StatusText = _services.Localizer["Schema.ConnectionRequired"];
            return null;
        }

        try
        {
            var resolved = await _host.ResolveConnectionAsync(connection, CancellationToken.None)
                .ConfigureAwait(true);
            return (service, BuildConnectionString(resolved));
        }
        catch (Exception ex)
        {
            _host.StatusText = _services.Localizer.Format("Schema.TableOperationFailed", ex.Message);
            return null;
        }
    }

    private static string BuildConnectionString(QueryConnection connection)
    {
        var builder = new DbConnectionStringBuilder();
        if (!string.IsNullOrWhiteSpace(connection.ConnectionString))
        {
            builder.ConnectionString = connection.ConnectionString;
        }

        if (!string.IsNullOrWhiteSpace(connection.AttachFile) && !builder.ContainsKey("Data Source"))
        {
            builder["Data Source"] = connection.AttachFile;
        }

        return builder.ConnectionString;
    }
}