using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;
using Microsoft.Extensions.Logging;

namespace LinqCode.PluginHost.Loading;

/// <summary>
/// 插件上下文：受限服务 + 注册入口。注册只在 InitializeAsync 期间开放；
/// 越权注册能力抛 PLG008，卸载后上下文失效。
/// </summary>
internal sealed class PluginContext : IPluginContext
{
    private readonly PluginManifest _manifest;
    private readonly PluginPermissions _granted;
    private readonly PluginRegistry _registry;
    private readonly ILogger? _logger;
    private readonly object _gate = new();
    private bool _registrationOpen;
    private bool _closed;

    public PluginContext(
        PluginManifest manifest,
        string dataFolder,
        string tempFolder,
        PluginPermissions granted,
        PluginRegistry registry,
        IPluginClipboardBackend? clipboard,
        IReadOnlyCollection<string> processWhitelist,
        ILogger? logger)
    {
        _manifest = manifest;
        _granted = granted;
        _registry = registry;
        _logger = logger;

        DataFolder = dataFolder;
        TempFolder = tempFolder;
        Logger = new PluginLogger(logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, manifest.Id);
        Settings = new PluginSettingsStore(dataFolder);
        Files = new PluginFileSystem(dataFolder, tempFolder, granted);
        Http = new PluginHttpClient(granted);
        Processes = new PluginProcessHost(granted, processWhitelist);
        Clipboard = new PluginClipboard(granted, clipboard);
    }

    public string PluginId => _manifest.Id;

    public Version HostVersion { get; init; } = new(1, 0, 0);

    public IPluginLogger Logger { get; }

    public string DataFolder { get; }

    public string TempFolder { get; }

    public IPluginSettings Settings { get; }

    public IPluginFileSystem Files { get; }

    public IPluginHttpClient Http { get; }

    public IPluginProcessHost Processes { get; }

    public IPluginClipboard Clipboard { get; }

    public bool HasPermission(PluginPermissions permission) => (_granted & permission) == permission;

    public void OpenRegistration()
    {
        lock (_gate)
        {
            ThrowIfClosed();
            _registrationOpen = true;
        }
    }

    public void CloseRegistration()
    {
        lock (_gate)
        {
            _registrationOpen = false;
        }
    }

    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _registrationOpen = false;
        }
    }

    public void RegisterDataContextDriver(string id, Func<DataContextDriver> factory)
    {
        EnsureRegistration(PluginCapabilities.DataContextDriver, "dataContextDriver");
        _registry.AddDriver(PluginId, id, factory);
    }

    public void RegisterResultRenderer(IResultRenderer renderer)
    {
        EnsureRegistration(PluginCapabilities.ResultRenderer, "resultRenderer");
        _registry.AddRenderer(PluginId, renderer);
    }

    public void RegisterCommandProvider(ICommandProvider provider)
    {
        EnsureRegistration(PluginCapabilities.Commands, "commands");
        _registry.AddCommandProvider(PluginId, provider);
    }

    public void RegisterLanguageProvider(ILanguageProvider provider)
    {
        EnsureRegistration(PluginCapabilities.Language, "language");
        _registry.AddLanguage(PluginId, provider);
    }

    private void EnsureRegistration(PluginCapabilities capability, string capabilityName)
    {
        lock (_gate)
        {
            ThrowIfClosed();
            if (!_registrationOpen)
            {
                throw new PluginCapabilityException(
                    PluginErrorCodes.Capability,
                    "插件只能在初始化期间注册扩展点");
            }
        }

        if ((_manifest.Capabilities & capability) != capability)
        {
            _logger?.LogWarning(
                "插件 {PluginId} 未声明能力 {Capability}，注册被拒绝",
                PluginId,
                capabilityName);
            throw new PluginCapabilityException(
                PluginErrorCodes.Capability,
                $"插件未声明能力 {capabilityName}，不能注册对应扩展点");
        }
    }

    private void ThrowIfClosed()
    {
        if (_closed)
        {
            throw new PluginCapabilityException(PluginErrorCodes.Capability, "插件上下文已关闭");
        }
    }
}
