using LinqCode.Abstractions.Plugins;

namespace LinqCode.Extensibility;

/// <summary>插件入口。实现类型必须公开、非抽象、有无参构造。</summary>
public interface IPlugin
{
    /// <summary>清单中的元数据，宿主加载后校验一致性。</summary>
    PluginMetadata Metadata { get; }

    /// <summary>初始化：只做注册，不做耗时 I/O。超时 10 秒。</summary>
    ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken);

    /// <summary>关闭：释放资源、解除订阅。超时 5 秒。</summary>
    ValueTask ShutdownAsync(CancellationToken cancellationToken);
}

public sealed record PluginMetadata(
    string Id,
    string Name,
    string Version,
    string ApiVersion,
    PluginCapabilities Capabilities);

/// <summary>宿主提供给插件的受限上下文；注册只能在初始化期间调用。</summary>
public interface IPluginContext
{
    string PluginId { get; }

    Version HostVersion { get; }

    IPluginLogger Logger { get; }

    /// <summary>插件专属数据目录，已创建，可读写（无需 fileWrite 权限）。</summary>
    string DataFolder { get; }

    /// <summary>插件专属临时目录，退出时可清理。</summary>
    string TempFolder { get; }

    IPluginSettings Settings { get; }

    /// <summary>未授予 FileRead/FileWrite 时访问即抛 PluginPermissionException。</summary>
    IPluginFileSystem Files { get; }

    /// <summary>未授予 Network 时访问即抛 PluginPermissionException。</summary>
    IPluginHttpClient Http { get; }

    /// <summary>未授予 Process 时访问即抛 PluginPermissionException。</summary>
    IPluginProcessHost Processes { get; }

    /// <summary>未授予 Clipboard 时访问即抛 PluginPermissionException。</summary>
    IPluginClipboard Clipboard { get; }

    bool HasPermission(PluginPermissions permission);

    void RegisterDataContextDriver(string id, Func<DataContextDriver> factory);

    void RegisterResultRenderer(IResultRenderer renderer);

    void RegisterCommandProvider(ICommandProvider provider);

    void RegisterLanguageProvider(ILanguageProvider provider);
}

public interface IPluginLogger
{
    void Debug(string message);

    void Info(string message);

    void Warn(string message, Exception? exception = null);

    void LogError(string message, Exception? exception = null);
}

public interface IPluginSettings
{
    string? GetValue(string key);

    void SetValue(string key, string value);

    void Save();
}

public interface IPluginFileSystem
{
    /// <summary>只允许访问用户显式选择的目录与 DataFolder/TempFolder。</summary>
    bool CanAccess(string fullPath);

    string ReadAllText(string fullPath);

    Task<string> ReadAllTextAsync(string fullPath, CancellationToken cancellationToken);

    void WriteAllText(string fullPath, string contents);

    Task WriteAllTextAsync(string fullPath, string contents, CancellationToken cancellationToken);

    IReadOnlyList<string> EnumerateFiles(string directory, string pattern, bool recursive);
}

public interface IPluginHttpClient
{
    /// <summary>仅允许 http/https；私网/回环/元数据地址被拒绝。</summary>
    Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}

public interface IPluginProcessHost
{
    /// <summary>只允许启动白名单可执行文件；参数显式传入。</summary>
    Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

public interface IPluginClipboard
{
    string? GetText();

    void SetText(string text);
}

/// <summary>插件违反能力/权限约束时抛出；Code 使用 PLG 段位。</summary>
public sealed class PluginCapabilityException : Exception
{
    public PluginCapabilityException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}

public sealed class PluginPermissionException : Exception
{
    public PluginPermissionException(string permission, string message)
        : base(message)
    {
        Permission = permission;
    }

    public string Permission { get; }
}
