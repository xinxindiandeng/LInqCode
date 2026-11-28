using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;
using LinqCode.Core.Tools;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Commands;
using LinqCode.UI.Debugging;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Editor;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Schema;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Shell;

public partial class MainViewModel
{
    public event EventHandler? SchemaRefreshRequested;

    /// <summary>首帧后装载连接与示例库：磁盘读取和建库不占启动关键路径。</summary>
    public async Task InitializeConnectionsAsync()
    {
        if (_connectionRepository is not { } repository)
        {
            return;
        }

        try
        {
            await repository.LoadAsync().ConfigureAwait(true);
            if (_initializeSampleDatabase is not null)
            {
                await Task.Run(_initializeSampleDatabase).ConfigureAwait(true);
            }

            _connections.Reload();
            // 初始空白标签没有连接头：装载完成后补选首个连接并写回头部，
            // 否则用户点运行会得到“无连接”，与装载前行为不一致。
            if (SelectedConnection is null
                && Connections.Count > 0
                && SelectedTab?.Document.Header.Connection is null)
            {
                SelectedConnection = Connections[0];
            }
        }
        catch (Exception ex)
        {
            _reporter.Report(ex, "Connections.Initialize");
            StatusText = ex.Message;
        }
    }

    /// <summary>新环境里点一下就把示例库建好、把连接登记上，再刷新 Schema。</summary>
    private void InitializeSampleDatabase()
    {
        if (_initializeSampleDatabase is null)
        {
            return;
        }

        try
        {
            _initializeSampleDatabase();
            _connections.Reload(SelectedConnection?.Id);
            SchemaRefreshRequested?.Invoke(this, EventArgs.Empty);
            StatusText = _localizer["Status.SampleInitialized"];
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    public ObservableCollection<ConnectionInfo> Connections { get; } = new();

    public SchemaLoader? SchemaLoader { get; }

    public ISemanticService? SemanticService { get; }

    public ConnectionInfo? SelectedConnection
    {
        get => _selectedConnection;
        set
        {
            if (SetProperty(ref _selectedConnection, value))
            {
                if (!_connections.IsSyncing)
                {
                    _connections.SyncToSelectedTab(value);
                }

                RaiseCommandStates();
            }
        }
    }

    /// <summary>双击表/视图打开数据编辑；其余节点把对象名追加到当前查询。</summary>
    public void ActivateSchemaNode(SchemaNode node)
    {
        if (node.Kind is SchemaNodeKind.Table or SchemaNodeKind.View && _database.IsAvailable)
        {
            _ = _database.EditDataAsync(node);
            return;
        }

        _connections.ActivateNode(node);
    }

    /// <summary>Schema 树右键/管理菜单的统一入口。</summary>
    public Task ExecuteSchemaCommandAsync(SchemaCommandKind command, SchemaNode? node) => command switch
    {
        SchemaCommandKind.EditData => _database.EditDataAsync(node),
        SchemaCommandKind.NewTable => _database.CreateTableAsync(),
        SchemaCommandKind.RenameTable => _database.RenameTableAsync(node),
        SchemaCommandKind.DropTable => _database.DropTableAsync(node),
        SchemaCommandKind.OpenDatabaseManager => _database.OpenManagerAsync(node),
        // 右键的是表：管理窗口直接定位到它。
        SchemaCommandKind.OpenTableManager => _database.OpenManagerAsync(node, node?.Name),
        _ => Task.CompletedTask,
    };

    ObservableCollection<ConnectionInfo> IConnectionHost.Connections => Connections;

    ConnectionInfo? IConnectionHost.SelectedConnection
    {
        get => SelectedConnection;
        set => SelectedConnection = value;
    }

    QueryTabViewModel? IConnectionHost.SelectedTab => SelectedTab;

    SchemaLoader? IConnectionHost.SchemaLoader => SchemaLoader;

    string IConnectionHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    void IConnectionHost.RefreshSchema() => SchemaRefreshRequested?.Invoke(this, EventArgs.Empty);

    ConnectionInfo? IDatabaseHost.SelectedConnection => SelectedConnection;

    string IDatabaseHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    void IDatabaseHost.RefreshSchema() => SchemaRefreshRequested?.Invoke(this, EventArgs.Empty);

    ObservableCollection<ConnectionInfo> IDatabaseHost.Connections => Connections;

    async Task<QueryConnection> IDatabaseHost.ResolveConnectionAsync(
        ConnectionInfo connection,
        CancellationToken cancellationToken)
    {
        if (_resolveConnection is not null)
        {
            return await _resolveConnection(connection, cancellationToken).ConfigureAwait(true);
        }

        return new QueryConnection
        {
            Name = connection.Name,
            DriverId = connection.DriverId,
            ConnectionString = connection.ConnectionString ?? string.Empty,
            AttachFile = connection.AttachFile,
        };
    }

    void IPluginHost.RefreshConnectionDrivers(IEnumerable<ConnectionDriverOption> drivers) =>
        _connections.RefreshDrivers(drivers);

}
