using System.IO;
using LinqCode.Platform.Abstractions;

namespace LinqCode.Arc.Services.Platform;

/// <summary>
/// 便携版平台服务：只用 BCL 里的跨平台 API，不引任何 <c>*-windows</c> 工程。
/// </summary>
/// <remarks>
/// 存在的理由：Avalonia 前端要能在 Windows / macOS / Linux 上跑，
/// 而 <c>LinqCode.Platform.Windows</c> 的目标框架是 <c>net10.0-windows</c>（DPAPI、注册表、命名互斥体），
/// 一个 <c>net10.0</c> 的工程根本引用不了它。所以这里给一份契约的便携实现，
/// 需要平台增强时由启动器注入（同一个接口，不改进程内的任何调用点）。
/// <para>
/// 各项能力的诚实标注见 <see cref="Capabilities"/>：只有真正做了的才报，没做的不假装。
/// </para>
/// </remarks>
public sealed class ArcPlatformServices : IPlatformServices
{
    public ArcPlatformServices(Func<bool>? isDarkMode = null, string? appRoot = null)
    {
        Paths = new ArcAppPaths(appRoot);
        Passwords = new ArcPasswordStore();
        SingleInstance = new ArcSingleInstance(Path.Combine(Paths.LocalAppData, "arc-instance.lock"));
        Theme = new ArcThemeService(isDarkMode ?? (() => false));
        FileDialogs = new ArcFileDialogService();

        Capabilities = PlatformCapabilities.SingleInstance | PlatformCapabilities.SystemTheme;
    }

    public PlatformKind Kind => OperatingSystem.IsWindows()
        ? PlatformKind.Windows
        : OperatingSystem.IsMacOS()
            ? PlatformKind.MacOS
            : OperatingSystem.IsLinux()
                ? PlatformKind.Linux
                : PlatformKind.Unknown;

    public PlatformCapabilities Capabilities { get; }

    public IAppPaths Paths { get; }

    public IPasswordStore Passwords { get; }

    public ISingleInstance SingleInstance { get; }

    public IThemeService Theme { get; }

    public IFileDialogService FileDialogs { get; }
}

/// <summary>应用目录：全部走 <see cref="Environment.SpecialFolder"/>，三个系统都有对应实现。</summary>
/// <param name="appRoot">
/// 便携根目录。给了就接管「本地 + 漫游」两个数据目录（测试、绿色版都靠它把磁盘写入关进一个临时目录）；
/// 留空则按平台惯例落在用户配置目录下的 <c>Lp</c>。
/// </param>
internal sealed class ArcAppPaths(string? appRoot = null) : IAppPaths
{
    private readonly string? _appRoot = appRoot;

    private string LocalRoot => _appRoot ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LinqCode");

    // 漫游目录也认 appRoot：否则「便携模式」仍会把插件状态与数据写进用户配置目录，
    // 一边声称可携带一边留一地垃圾。
    public string RoamingAppData => _appRoot is null
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LinqCode")
        : Path.Combine(_appRoot, "roaming");

    public string LocalAppData => LocalRoot;

    public string Temp => Path.GetTempPath();

    public string RecoveryDirectory => Path.Combine(LocalAppData, "arc", "recovery");

    public string CompileCacheDirectory => Path.Combine(LocalAppData, "arc", "compile-cache");

    public string LogDirectory => Path.Combine(LocalAppData, "arc", "logs");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(LocalAppData);
        Directory.CreateDirectory(RecoveryDirectory);
        Directory.CreateDirectory(CompileCacheDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}

/// <summary>
/// 凭据存储的便携实现：只在内存里活一轮，进程退出即丢。
/// </summary>
/// <remarks>
/// 刻意不落盘：没有 DPAPI / Keychain 时，把口令写到普通文件等于降级成明文。
/// <see cref="IsAvailable"/> 如实返回 false，调用方看到它就知道「这次会话里存不住」。
/// 需要持久化的场景应该由启动器注入 Windows 的 DPAPI 实现。
/// </remarks>
internal sealed class ArcPasswordStore : IPasswordStore
{
    private readonly Dictionary<string, string> _secrets = new(StringComparer.Ordinal);

    public bool IsAvailable => false;

    public Task SetAsync(string key, string secret, CancellationToken cancellationToken = default)
    {
        _secrets[key] = secret;
        return Task.CompletedTask;
    }

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(_secrets.TryGetValue(key, out var secret) ? secret : null);

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        _secrets.Remove(key);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 单实例：用「独占打开一个锁文件」实现，这一招三个系统都成立，不需要命名互斥体。
/// </summary>
/// <remarks>
/// 第二实例转发启动参数需要进程间通信（Windows 用命名管道），便携层不假装能做：
/// <see cref="TryNotifyPrimary"/> 返回 false，调用方据此自己决定提示什么。
/// </remarks>
internal sealed class ArcSingleInstance(string lockPath) : ISingleInstance
{
    private FileStream? _lock;

    public bool IsPrimary => _lock is not null;

    public event EventHandler<SingleInstanceActivationEventArgs>? Activated;

    public bool TryAcquire()
    {
        if (_lock is not null)
        {
            return true;
        }

        try
        {
            var directory = Path.GetDirectoryName(lockPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // FileShare.None 是这里的锁：第二个进程拿不到句柄就会抛 IOException。
            _lock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool TryNotifyPrimary(IReadOnlyList<string> arguments)
    {
        // 没接 IPC：宁可如实说「没送到」，也不要让调用方以为第二个实例的路径被打开了。
        _ = arguments;
        _ = Activated;
        return false;
    }

    public void Dispose()
    {
        _lock?.Dispose();
        _lock = null;
    }
}

/// <summary>深浅色探针：真正的判断由界面侧传入（它才知道当前主题变体）。</summary>
internal sealed class ArcThemeService(Func<bool> probe) : IThemeService
{
    public bool IsDarkMode => probe();
}

/// <summary>
/// 文件对话框：便携层不实现，返回 null。
/// </summary>
/// <remarks>
/// 平台自带的对话框在 Avalonia 里是 <c>StorageProvider</c> 的异步 API，与本契约的同步签名对不上；
/// 等接入「打开/保存文件」时一并把契约改成异步，而不是在这里塞一个假的同步实现。
/// </remarks>
internal sealed class ArcFileDialogService : IFileDialogService
{
    public string? PickOpenFile(string title, string filter)
    {
        _ = title;
        _ = filter;
        return null;
    }

    public string? PickSaveFile(string title, string filter, string? suggestedFileName)
    {
        _ = title;
        _ = filter;
        _ = suggestedFileName;
        return null;
    }
}
