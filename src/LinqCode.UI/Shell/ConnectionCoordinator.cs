using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Schema;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Schema;
using Microsoft.Win32;

namespace LinqCode.UI.Shell;

/// <summary>连接面板与 Schema 需要的主视图能力。</summary>
internal interface IConnectionHost
{
    ObservableCollection<ConnectionInfo> Connections { get; }

    ConnectionInfo? SelectedConnection { get; set; }

    QueryTabViewModel? SelectedTab { get; }

    SchemaLoader? SchemaLoader { get; }

    string StatusText { get; set; }

    void RefreshSchema();
}

internal sealed record ConnectionServices(
    IConnectionRepository? Repository,
    IReadOnlyList<ConnectionDriverOption> BaseDrivers,
    Func<ConnectionInfo, string?, ConnectionTestResult>? Tester,
    ILocalizer Localizer,
    ITableDataService? TableData = null,
    Func<string, string>? CreateDatabaseFile = null);

/// <summary>连接的增删改、当前连接的同步，以及 Schema 节点插入。</summary>
internal sealed partial class ConnectionCoordinator
{
    private readonly IConnectionHost _host;
    private readonly ConnectionServices _services;
    private readonly List<ConnectionDriverOption> _drivers;
    private bool _syncing;

    public ConnectionCoordinator(IConnectionHost host, ConnectionServices services)
    {
        _host = host;
        _services = services;
        _drivers = new List<ConnectionDriverOption>(services.BaseDrivers);
    }

    /// <summary>程序化切换选中连接期间为 true，避免把连接再回写到标签页头部形成回路。</summary>
    public bool IsSyncing => _syncing;

    public bool CanAdd => _services.Repository is not null;

    public bool CanEdit => _services.Repository is not null && _host.SelectedConnection is not null;

    public bool CanCreateDatabase =>
        _services.Repository is not null &&
        _services.TableData is not null &&
        _services.CreateDatabaseFile is not null;

    public bool CanOpenDatabase => _services.Repository is not null && _services.TableData is not null;

    private ConnectionInfo? Find(ConnectionHeader header)
    {
        if (Guid.TryParse(header.Id, out var id))
        {
            var byId = _host.Connections.FirstOrDefault(connection => connection.Id == id);
            if (byId is not null)
            {
                return byId;
            }
        }

        return string.IsNullOrWhiteSpace(header.DisplayName)
            ? null
            : _host.Connections.FirstOrDefault(connection =>
                string.Equals(connection.Name, header.DisplayName, StringComparison.OrdinalIgnoreCase));
    }
}
