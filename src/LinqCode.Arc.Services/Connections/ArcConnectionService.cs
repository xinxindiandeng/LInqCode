using System.Data.Common;
using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Drivers.EFCore;
using LinqCode.Drivers.EFCore.Database;
using LinqCode.Runtime.Connections;

namespace LinqCode.Arc.Services.Connections;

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

    /// <summary>
    /// SQLite 数据源文件的绝对路径；不是 SQLite 连接时为 <c>null</c>。
    /// 判定逻辑在 <see cref="ConnectionSource"/>，WPF 用的是同一份。
    /// </summary>
    public string? SourcePath => ConnectionSource.SqlitePath(_info);

    /// <summary>
    /// 数据源文件已经不在了。只对 SQLite 有意义：其它驱动无法从本地判断可达性，
    /// 一律按「可能可达」处理，避免把远端连接误判成失效而删掉。
    /// </summary>
    public bool IsMissing => ConnectionSource.IsMissing(_info);

    /// <summary>
    /// 离屏验收留下的连接：名字是 <c>lp-arc-shot-&lt;guid&gt;</c>，指向临时库。
    /// </summary>
    /// <remarks>
    /// 单看「文件不存在」清不干净这类残留——验收建完库有时没删掉文件，
    /// 连接和空库就一直躺在列表里。名字前缀是本项目的保留标记，用户不会这样命名。
    /// </remarks>
    public bool IsVerificationArtifact =>
        Name.StartsWith(ArcConnectionService.VerificationDatabasePrefix, StringComparison.OrdinalIgnoreCase)
        && SourcePath is not null;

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
        RefreshStatus();
    }

    /// <summary>重新求值数据源路径与可达性并通知绑定（刷新列表、清理前调用）。</summary>
    public void RefreshStatus()
    {
        RaisePropertyChanged(nameof(SourcePath));
        RaisePropertyChanged(nameof(IsMissing));
        RaisePropertyChanged(nameof(IsVerificationArtifact));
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
public sealed partial class ArcConnectionService
{
    /// <summary>与 WPF 版一致的示例连接名；同名连接存在时不再重复创建。</summary>
    public const string SampleConnectionName = SampleDatabase.ConnectionName;

    /// <summary>离屏验收建的临时库名字前缀。<c>--shot</c> 与清理逻辑共用这一份。</summary>
    public const string VerificationDatabasePrefix = "lp-arc-shot-";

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

    /// <summary>重新扫描仓库；Schema 树也应当跟着刷新。</summary>
    public void Reload()
    {
        LoadFromDisk();
        Rebuild();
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
}
