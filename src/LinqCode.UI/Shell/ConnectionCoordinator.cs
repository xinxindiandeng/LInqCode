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
internal sealed class ConnectionCoordinator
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

    public void Reload(Guid? selectId = null)
    {
        // 清空/重建期间 ComboBox 会把 SelectedItem=null 回写，必须整体屏蔽回写回路。
        _syncing = true;
        try
        {
            _host.Connections.Clear();
            if (_services.Repository is { } repository)
            {
                foreach (var connection in repository.Connections)
                {
                    _host.Connections.Add(connection);
                }

                _host.SelectedConnection = selectId is { } id
                    ? _host.Connections.FirstOrDefault(connection => connection.Id == id)
                    : _host.Connections.FirstOrDefault();
            }
            else
            {
                _host.SelectedConnection = null;
            }
        }
        finally
        {
            _syncing = false;
        }

        var repo = _services.Repository;
        if (repo is null)
        {
            return;
        }

        SyncFromTab(_host.SelectedTab);

        if (repo.LastWarnings.Count > 0)
        {
            _host.StatusText = repo.LastWarnings[0];
        }
    }

    /// <summary>标签页切换时把其头部声明的连接同步到连接选择器。</summary>
    public void SyncFromTab(QueryTabViewModel? tab)
    {
        var header = tab?.Document.Header.Connection;
        var matched = header is null ? null : Find(header);
        _syncing = true;
        try
        {
            _host.SelectedConnection = matched;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>用户在连接选择器里改了连接，写回当前标签页头部。</summary>
    public void SyncToSelectedTab(ConnectionInfo? connection)
    {
        if (_host.SelectedTab is not { } tab)
        {
            return;
        }

        if (connection is null)
        {
            tab.SetHeaderConnection(null, null);
            return;
        }

        var id = connection.Id == Guid.Empty ? null : connection.Id.ToString("D");
        var header = tab.Document.Header.Connection;
        if (header is not null
            && string.Equals(header.Id, id, StringComparison.OrdinalIgnoreCase)
            && string.Equals(header.DisplayName, connection.Name, StringComparison.Ordinal))
        {
            return;
        }

        tab.SetHeaderConnection(id, connection.Name);
    }

    /// <summary>插件加载后重算可用驱动：内置驱动打底，插件驱动去重追加。</summary>
    public void RefreshDrivers(IEnumerable<ConnectionDriverOption> pluginDrivers)
    {
        _drivers.Clear();
        _drivers.AddRange(_services.BaseDrivers);
        foreach (var driver in pluginDrivers)
        {
            if (_drivers.All(option => !string.Equals(option.Id, driver.Id, StringComparison.OrdinalIgnoreCase)))
            {
                _drivers.Add(new ConnectionDriverOption(driver.Id, driver.Name));
            }
        }
    }

    public void Add()
    {
        if (_services.Repository is not { } repository)
        {
            return;
        }

        var dialog = new ConnectionDialog(_drivers, repository, null, _services.Tester)
        {
            Owner = Application.Current?.MainWindow,
        };

        if (dialog.ShowDialog() == true)
        {
            Reload(dialog.SavedConnection?.Id);
            _host.RefreshSchema();
        }
    }

    public void Edit()
    {
        if (_services.Repository is not { } repository || _host.SelectedConnection is not { } selected)
        {
            return;
        }

        var dialog = new ConnectionDialog(_drivers, repository, selected, _services.Tester)
        {
            Owner = Application.Current?.MainWindow,
        };

        if (dialog.ShowDialog() == true)
        {
            Reload(dialog.SavedConnection?.Id);
            _host.RefreshSchema();
        }
    }

    public async Task DeleteAsync()
    {
        if (_services.Repository is not { } repository || _host.SelectedConnection is not { } selected)
        {
            return;
        }

        var answer = MessageBox.Show(
            _services.Localizer.Format("Schema.ConfirmDelete", selected.Name),
            _services.Localizer["App.Title"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        await repository.DeleteAsync(selected.Id).ConfigureAwait(true);
        _host.SchemaLoader?.Invalidate();
        Reload();
        _host.RefreshSchema();
    }

    /// <summary>
    /// 批量移除数据源文件已不存在的 SQLite 连接，返回移除条数。
    /// </summary>
    /// <remarks>
    /// 判定用 <see cref="ConnectionSource"/>，与 Arc 侧同一份：这类记录通常来自离屏验收与临时库，
    /// 库里早没了，只剩连接定义指向空路径。远端驱动不参与，本地判不了可达性。
    /// </remarks>
    public async Task<int> PruneUnreachableAsync()
    {
        if (_services.Repository is not { } repository)
        {
            return 0;
        }

        var stale = repository.Connections.Where(ConnectionSource.IsMissing).ToArray();
        if (stale.Length == 0)
        {
            _host.StatusText = _services.Localizer["Schema.PruneNone"];
            return 0;
        }

        var answer = MessageBox.Show(
            _services.Localizer.Format("Schema.ConfirmPrune", stale.Length),
            _services.Localizer["App.Title"],
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return 0;
        }

        foreach (var info in stale)
        {
            await repository.DeleteAsync(info.Id).ConfigureAwait(true);
        }

        _host.SchemaLoader?.Invalidate();
        Reload();
        _host.RefreshSchema();
        _host.StatusText = _services.Localizer.Format("Schema.PruneResult", stale.Length);
        return stale.Length;
    }

    /// <summary>新建 SQLite 文件并登记成连接；文件路径以 Data Source 写入连接串。</summary>
    public async Task CreateDatabaseAsync()
    {
        if (!CanCreateDatabase)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = _services.Localizer["Schema.NewDatabase"],
            Filter = "SQLite (*.db;*.sqlite)|*.db;*.sqlite|All files (*.*)|*.*",
            DefaultExt = ".db",
            FileName = "database.db",
            AddExtension = true,
            OverwritePrompt = true,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var path = _services.CreateDatabaseFile!(dialog.FileName);
            await RegisterDatabaseAsync(path).ConfigureAwait(true);
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseCreated", path);
        }
        catch (Exception ex)
        {
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseCreateFailed", ex.Message);
        }
    }

    /// <summary>打开已有 SQLite 文件并登记成连接。</summary>
    public async Task OpenDatabaseAsync()
    {
        if (!CanOpenDatabase)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = _services.Localizer["Schema.OpenDatabase"],
            Filter = "SQLite (*.db;*.sqlite;*.db3)|*.db;*.sqlite;*.db3|All files (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            await RegisterDatabaseAsync(dialog.FileName).ConfigureAwait(true);
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseOpened", dialog.FileName);
        }
        catch (Exception ex)
        {
            _host.StatusText = _services.Localizer.Format("Schema.DatabaseOpenFailed", ex.Message);
        }
    }

    private async Task RegisterDatabaseAsync(string path)
    {
        var repository = _services.Repository!;
        var driverId = _services.TableData!.DriverId;
        var connectionString = $"Data Source={path}";

        var existing = repository.Connections.FirstOrDefault(connection =>
            string.Equals(connection.DriverId, driverId, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(connection.ConnectionString, connectionString, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            Reload(existing.Id);
            _host.RefreshSchema();
            return;
        }

        var connection = new ConnectionInfo
        {
            Name = UniqueName(repository, Path.GetFileNameWithoutExtension(path)),
            DriverId = driverId,
            ConnectionString = connectionString,
        };

        await repository.SaveAsync(connection).ConfigureAwait(true);
        _host.SchemaLoader?.Invalidate();
        Reload(connection.Id);
        _host.RefreshSchema();
    }

    private static string UniqueName(IConnectionRepository repository, string baseName)
    {
        var name = string.IsNullOrWhiteSpace(baseName) ? "database" : baseName;
        if (repository.FindByName(name) is null)
        {
            return name;
        }

        for (var index = 2; ; index++)
        {
            var candidate = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} ({1})", name, index);
            if (repository.FindByName(candidate) is null)
            {
                return candidate;
            }
        }
    }

    /// <summary>双击 Schema 节点时把对象名追加到当前查询，便于快速引用。</summary>
    public void ActivateNode(SchemaNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (_host.SelectedTab is not { } tab)
        {
            return;
        }

        tab.Code = string.IsNullOrWhiteSpace(tab.Code)
            ? node.Name
            : tab.Code.TrimEnd() + Environment.NewLine + node.Name;
        _host.StatusText = node.Name;
    }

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
