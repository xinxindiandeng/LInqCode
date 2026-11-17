using System.Data.Common;
using System.Globalization;
using System.IO;
using Lp.Abstractions.Collections;
using Lp.Abstractions.Connections;
using Lp.Arc.Services.Mvvm;
using Lp.Drivers.EFCore;
using Lp.Drivers.EFCore.Database;
using Lp.Runtime.Connections;

namespace Lp.Arc.Services.Connections;

/// <summary>连接对话框里的驱动下拉项。</summary>
public sealed record ArcConnectionDriver(string Id, string Name);

/// <summary>试连接结果；消息已由驱动侧脱敏。</summary>
public sealed record ArcConnectionTestResult(bool Success, string Message);

/// <summary>
/// 一个连接在界面上的投影。仓库按 id 替换底层对象时它保持不变，
/// 于是文档里选中的连接不会因为「编辑了一次」而指向一个已经不在列表里的旧对象。
/// </summary>
public sealed class ArcConnection : ObservableObject
{
    private ConnectionInfo _info;

    public ArcConnection(ConnectionInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _info = info;
    }

    public ConnectionInfo Info => _info;

    public Guid Id => _info.Id;

    public string Name => _info.Name;

    public string DriverId => _info.DriverId;

    public string ConnectionString => _info.ConnectionString ?? string.Empty;

    /// <summary>连接串里的数据源，只用于显示；不会包含密码（仓库保存前已拆走）。</summary>
    public string Description
    {
        get
        {
            var driver = EfCoreDrivers.Find(DriverId);
            if (driver is not EfCoreDriverBase ef)
            {
                return DriverId;
            }

            try
            {
                return ef.GetConnectionDescription(_info);
            }
            catch (ArgumentException)
            {
                return _info.ConnectionString ?? DriverId;
            }
        }
    }

    /// <summary>是否引用了平台密钥库里的密码；界面据此显示只读提示。</summary>
    public bool HasPasswordReference => !string.IsNullOrEmpty(_info.PasswordRef);

    public override string ToString() => Name;

    internal void Update(ConnectionInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _info = info;
        RaisePropertyChanged(nameof(Name));
        RaisePropertyChanged(nameof(DriverId));
        RaisePropertyChanged(nameof(ConnectionString));
        RaisePropertyChanged(nameof(Description));
        RaisePropertyChanged(nameof(HasPasswordReference));
    }
}

/// <summary>
/// 连接管理门面：仓库读写、内置示例库、试连接与执行快照解析。
/// </summary>
/// <remarks>
/// 与 WPF 版 <c>ConnectionCoordinator</c> 的分工相同，但不认识 TreeView / 对话框：
/// 界面只拿 <see cref="Connections"/> 与几个异步动作，Schema 树由
/// <see cref="ArcSchemaService"/> 单独负责。
/// <para>
/// 密码策略：仓库只在 <see cref="ISecretStore.IsAvailable"/> 为真时接收明文；
/// Arc 的便携平台层没有密钥库，因此带密码的连接会在保存那一刻被拒绝，
/// 界面必须把这条拒绝原因原样告诉用户（SQLite 不需要密码）。
/// </para>
/// </remarks>
public sealed class ArcConnectionService
{
    /// <summary>与 WPF 版一致的示例连接名；同名连接存在时不再重复创建。</summary>
    public const string SampleConnectionName = SampleDatabase.ConnectionName;

    private readonly ConnectionRepository _repository;
    private readonly ISecretStore _secrets;
    private readonly string _sampleDirectory;

    public ArcConnectionService(
        ConnectionRepository repository,
        ISecretStore secrets,
        string sampleDirectory)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentException.ThrowIfNullOrWhiteSpace(sampleDirectory);

        _repository = repository;
        _secrets = secrets;
        _sampleDirectory = sampleDirectory;

        Drivers = EfCoreDrivers.CreateAll()
            .OfType<EfCoreDriverBase>()
            .Select(driver => new ArcConnectionDriver(driver.DriverId, driver.Name))
            .ToArray();

        LoadFromDisk();
        Rebuild();
    }

    /// <summary>读仓库 + 首次启动时建示例库，整段在线程池上跑完再返回。</summary>
    /// <remarks>
    /// 组装发生在界面线程：直接把异步链写在界面上等结果，续体一旦回灌界面线程就是
    /// 「同步等自己」；而磁盘枚举（首启还要建 SQLite 库）也不该占着界面线程做。
    /// 这里把 IO 挪到线程池、把死锁面消掉——冷启动的总等待时间不变，但界面不再承担磁盘工作。
    /// </remarks>
    private void LoadFromDisk() =>
        Task.Run(async () =>
        {
            await _repository.LoadAsync().ConfigureAwait(false);
            EnsureSampleConnection();
        }).GetAwaiter().GetResult();

    public IReadOnlyList<ArcConnectionDriver> Drivers { get; }

    public BulkObservableCollection<ArcConnection> Connections { get; } = new();

    /// <summary>仓库读取时产生的告警（损坏备份、明文密码被移除等）。</summary>
    public IReadOnlyList<string> Warnings => _repository.LastWarnings;

    /// <summary>示例库文件路径；首次启动时由 <see cref="SampleDatabase.EnsureCreated"/> 建好。</summary>
    public string SampleDatabasePath { get; private set; } = string.Empty;

    public ArcConnection? Find(Guid id) => Connections.FirstOrDefault(connection => connection.Id == id);

    public ArcConnection? FindByName(string name) => Connections.FirstOrDefault(connection =>
        string.Equals(connection.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>保存（新增或更新）连接；密码只在密钥库可用时才会被接收。</summary>
    public async Task<ArcConnection> SaveAsync(
        ConnectionInfo connection,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        // 后面的集合修改要回到调用方（界面）线程：这里不能 ConfigureAwait(false)。
        await _repository.SaveAsync(connection, password, cancellationToken).ConfigureAwait(true);

        var stored = _repository.FindById(connection.Id) ?? connection;
        var existing = Find(connection.Id);
        if (existing is null)
        {
            existing = new ArcConnection(stored);
            Connections.Add(existing);
        }
        else
        {
            existing.Update(stored);
        }

        return existing;
    }

    public async Task DeleteAsync(ArcConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        // Connections 绑定在界面上，Remove 必须在调用方线程执行。
        await _repository.DeleteAsync(connection.Id, cancellationToken).ConfigureAwait(true);
        Connections.Remove(connection);
    }

    /// <summary>新建 SQLite 文件并登记成连接，与 WPF 的「新建数据库」行为一致。</summary>
    public async Task<ArcConnection> CreateDatabaseAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = SqliteDatabase.Create(path);
        return await RegisterDatabaseAsync(fullPath, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>打开已有 SQLite 文件并登记成连接；同一文件已登记时直接复用。</summary>
    public async Task<ArcConnection> OpenDatabaseAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"数据库文件不存在：{fullPath}", fullPath);
        }

        return await RegisterDatabaseAsync(fullPath, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>数据编辑需要真实连接串；密码只会出现在内存里。</summary>
    public async Task<string> ResolveConnectionStringAsync(
        ArcConnection connection,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(connection, cancellationToken).ConfigureAwait(false);
        return resolved.ConnectionString ?? string.Empty;
    }

    /// <summary>把仓库里的连接定义解析成执行快照（密码只会出现在内存里）。</summary>
    public Task<QueryConnection> ResolveAsync(ArcConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return ConnectionResolver.ResolveAsync(connection.Info, _secrets, cancellationToken);
    }

    /// <summary>
    /// Schema 提供方需要 <see cref="IConnectionInfo"/>；把密码从密钥库解析进内存副本，
    /// 让「展开表结构」也能连上需要密码的库。
    /// </summary>
    public async Task<ConnectionInfo> ResolveInfoAsync(
        ArcConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var resolved = await ResolveAsync(connection, cancellationToken).ConfigureAwait(false);
        var info = connection.Info.Clone();
        info.ConnectionString = resolved.ConnectionString;
        info.PasswordRef = null;
        return info;
    }

    /// <summary>试连接。传入新输入的密码时用它，否则沿用仓库里的 secret:// 引用。</summary>
    public async Task<ArcConnectionTestResult> TestAsync(
        ConnectionInfo connection,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (EfCoreDrivers.Find(connection.DriverId) is not EfCoreDriverBase driver)
        {
            return new ArcConnectionTestResult(false, $"未安装驱动：{connection.DriverId}");
        }

        var probe = connection.Clone();
        if (!string.IsNullOrEmpty(password))
        {
            probe.ConnectionString = WithPassword(probe.ConnectionString, password);
            probe.PasswordRef = null;
        }
        else if (!string.IsNullOrEmpty(probe.PasswordRef))
        {
            var resolved = await ConnectionResolver
                .ResolveAsync(probe, _secrets, cancellationToken)
                .ConfigureAwait(false);
            probe.ConnectionString = resolved.ConnectionString;
            probe.PasswordRef = null;
        }

        var result = driver.TestConnectionDetailed(probe);
        return new ArcConnectionTestResult(result.Success, result.Success ? "连接成功。" : result.Error ?? "连接失败。");
    }

    /// <summary>重新扫描仓库；Schema 树也应当跟着刷新。</summary>
    public void Reload()
    {
        LoadFromDisk();
        Rebuild();
    }

    private async Task<ArcConnection> RegisterDatabaseAsync(string path, CancellationToken cancellationToken)
    {
        var connectionString = $"Data Source={path}";

        var existingInfo = _repository.Connections.FirstOrDefault(info =>
            string.Equals(info.DriverId, SqliteDriver.Id, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(info.ConnectionString, connectionString, StringComparison.OrdinalIgnoreCase));
        if (existingInfo is not null)
        {
            var existing = Find(existingInfo.Id);
            if (existing is not null)
            {
                return existing;
            }
        }

        var info = existingInfo ?? new ConnectionInfo
        {
            Name = UniqueName(Path.GetFileNameWithoutExtension(path)),
            DriverId = SqliteDriver.Id,
            ConnectionString = connectionString,
        };

        await _repository.SaveAsync(info, cancellationToken: cancellationToken).ConfigureAwait(true);
        var stored = _repository.FindById(info.Id) ?? info;
        var projection = Find(stored.Id);
        if (projection is not null)
        {
            projection.Update(stored);
            return projection;
        }

        projection = new ArcConnection(stored);
        Connections.Add(projection);
        return projection;
    }

    private string UniqueName(string baseName)
    {
        var name = string.IsNullOrWhiteSpace(baseName) ? "database" : baseName;
        if (_repository.FindByName(name) is null)
        {
            return name;
        }

        for (var index = 2; ; index++)
        {
            var candidate = string.Format(CultureInfo.InvariantCulture, "{0} ({1})", name, index);
            if (_repository.FindByName(candidate) is null)
            {
                return candidate;
            }
        }
    }

    private void EnsureSampleConnection()
    {
        SampleDatabasePath = SampleDatabase.EnsureCreated(_sampleDirectory);
        if (_repository.FindByName(SampleConnectionName) is not null)
        {
            return;
        }

        var sample = new ConnectionInfo
        {
            Name = SampleConnectionName,
            DriverId = SqliteDriver.Id,
            ConnectionString = $"Data Source={SampleDatabasePath}",
        };
        sample.Tags.Add("sample");
        _repository.SaveAsync(sample).GetAwaiter().GetResult();
    }

    private void Rebuild()
    {
        // 一次性换掉内容：逐条 Add 会在 Reset 通知之后继续发通知，
        // 绑定了连接列表的控件在重建容器期间撞上就是「集合已修改」。
        var items = new List<ArcConnection>(_repository.Connections.Count);
        foreach (var info in _repository.Connections)
        {
            items.Add(new ArcConnection(info));
        }

        Connections.ReplaceAll(items);
    }

    private static string WithPassword(string? connectionString, string password)
    {
        var builder = new DbConnectionStringBuilder();
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            builder.ConnectionString = connectionString;
        }

        builder["Password"] = password;
        return builder.ConnectionString;
    }
}
