using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Extensibility;
using LinqCode.PluginHost.Discovery;
using LinqCode.PluginHost.Loading;
using LinqCode.PluginHost.Modules;
using LinqCode.PluginHost.Permissions;
using Microsoft.Extensions.Logging;

namespace LinqCode.PluginHost;

/// <summary>
/// 插件宿主：发现、加载、权限征询、熔断、禁用与卸载。
/// 同时实现 IPluginManager，供 UI 通过 Abstractions 契约使用；
/// 并实现 <see cref="IPluginActivationSurface"/>，供模块内核驱动激活与挂起。
/// </summary>
public sealed partial class PluginHost : IPluginHost, IPluginManager, IPluginActivationSurface
{
    /// <summary>插件禁用状态的持久化文件名；与内核的 <c>modules-state.json</c> 分开放。</summary>
    public const string PluginStateFileName = "plugin-state.json";

    private readonly PluginHostOptions _options;
    private readonly ILogger? _logger;
    private readonly IErrorReporter? _reporter;
    private readonly PluginRegistry _registry = new();
    private readonly ModuleHealth _health;
    private readonly ModuleStateStore _stateStore;
    private readonly IContributionRegistry _contributions;
    private readonly PluginLoader _loader;
    private readonly ProcessPluginLoader _processLoader;
    private readonly PluginPermissionStore _permissionStore;
    private readonly PluginPermissionBroker _permissions;
    private readonly object _gate = new();
    private readonly Dictionary<string, PluginHandle> _handles = new(StringComparer.Ordinal);
    private readonly List<PluginDescriptor> _invalid = new();
    private readonly HashSet<string> _unloaded = new(StringComparer.Ordinal);
    private bool _loaded;
    private Task<PluginLoadReport>? _loadTask;

    public PluginHost(PluginHostOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = options.Logger;
        _reporter = options.Reporter;
        _health = new ModuleHealth(options.FailureWindow, options.FailureThreshold);
        _stateStore = new ModuleStateStore(options.StateRoot, PluginStateFileName);
        _contributions = options.Contributions ?? new ContributionRegistry();
        _permissionStore = new PluginPermissionStore(options.StateRoot, _logger);
        _permissions = new PluginPermissionBroker(options, _permissionStore, _logger);
        _loader = new PluginLoader(options, _registry, _permissions, _logger);
        _processLoader = new ProcessPluginLoader(options, _registry, _permissions, _logger);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<PluginDescriptor> Plugins
    {
        get
        {
            lock (_gate)
            {
                return _handles.Values
                    .Select(ToDescriptor)
                    .Concat(_invalid)
                    .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
                    .ToArray();
            }
        }
    }

    /// <summary>贡献表是唯一来源：未加载的插件也在这里，UI 不碰宿主内部状态。</summary>
    public IReadOnlyList<PluginCommandDescriptor> Commands =>
        _contributions.ForPoint(ContributionPoints.Command)
            .Select(item => item.Value)
            .OfType<PluginCommandDescriptor>()
            .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
            .ToArray();

    public IReadOnlyList<PluginDriverRegistration> Drivers =>
        _contributions.ForPoint(ContributionPoints.Driver)
            .Select(item => item.Value)
            .OfType<PluginDriverRegistration>()
            .OrderBy(driver => driver.Id, StringComparer.Ordinal)
            .ToArray();

    /// <summary>驱动工厂快照；App 用它把插件驱动并入连接类型列表。</summary>
    public IReadOnlyList<PluginDriverFactory> DriverFactories => _registry.DriverFactories;

    private PluginHandle GetHandle(string pluginId) =>
        TryGetHandle(pluginId, out var handle)
            ? handle
            : throw new InvalidOperationException($"插件不存在：{pluginId}");

    internal PluginHandle? FindHandle(string pluginId) =>
        TryGetHandle(pluginId, out var handle) ? handle : null;

    private bool TryGetHandle(string pluginId, out PluginHandle handle)
    {
        lock (_gate)
        {
            return _handles.TryGetValue(pluginId, out handle!);
        }
    }

    private void AddHandle(PluginHandle handle)
    {
        lock (_gate)
        {
            _handles[handle.Manifest.Id] = handle;
        }
    }

    private PluginHostEnvironment CreateEnvironment() => PluginHostEnvironment.FromOptions(_options);

    private static PluginLoadResult Result(PluginHandle handle) =>
        new(
            handle.Manifest.Id,
            handle.State == PluginState.Active,
            handle.State,
            handle.ErrorCode,
            handle.ErrorMessage);

    private static PluginDescriptor ToDescriptor(PluginHandle handle)
    {
        var manifest = handle.Manifest;
        return new PluginDescriptor(
            manifest.Id,
            manifest.Name,
            manifest.Version,
            manifest.ApiVersion,
            manifest.Capabilities,
            manifest.Permissions,
            handle.State,
            handle.ErrorCode,
            handle.ErrorMessage);
    }

    private static PluginDescriptor ToRejectedDescriptor(PluginDiscoveryItem item)
    {
        var manifest = item.Manifest;
        return new PluginDescriptor(
            item.Id ?? Path.GetFileName(item.Directory),
            manifest?.Name ?? Path.GetFileName(item.Directory),
            manifest?.Version ?? "-",
            manifest?.ApiVersion ?? "-",
            manifest?.Capabilities ?? PluginCapabilities.None,
            manifest?.Permissions ?? PluginPermissions.None,
            PluginState.Rejected,
            item.ErrorCode,
            item.ErrorMessage);
    }
}
