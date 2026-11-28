using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity;

/// <summary>模块生命周期编排：按依赖激活、租约保护、安全卸载和状态持久化。</summary>
public sealed partial class ModuleManager : IModuleManager, IAsyncDisposable, IDisposable
{
    private readonly ModuleRegistry _registry;
    private readonly ModuleGraph _graph;
    private readonly IReadOnlyDictionary<ModuleKind, IModuleLoader> _loaders;
    private readonly IServiceProvider _services;
    private readonly ModuleOptions _options;
    private readonly ModuleStateStore _stateStore;
    private readonly ModuleHealth _health;
    private readonly ContributionRegistry _contributions;
    private readonly ActivationScheduler _scheduler;
    private readonly LeaseManager _leases;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;
    private readonly IErrorReporter? _reporter;
    private readonly Dictionary<string, ModuleEntry> _entries;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _stateLock = new();
    private readonly object _idleGate = new();
    private readonly Dictionary<string, IdleTimer> _idleTimers = new(StringComparer.Ordinal);
    private int _disposed;

    public ModuleManager(
        ModuleRegistry registry,
        ModuleGraph graph,
        IEnumerable<IModuleLoader> loaders,
        IServiceProvider services,
        ModuleOptions options,
        ModuleStateStore stateStore,
        ModuleHealth health,
        ContributionRegistry contributions,
        ActivationScheduler scheduler,
        LeaseManager leases,
        ILoggerFactory loggerFactory,
        IErrorReporter? reporter = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _graph = graph ?? throw new ArgumentNullException(nameof(graph));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _health = health ?? throw new ArgumentNullException(nameof(health));
        _contributions = contributions ?? throw new ArgumentNullException(nameof(contributions));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _leases = leases ?? throw new ArgumentNullException(nameof(leases));
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<ModuleManager>();
        _reporter = reporter;

        var loadersByKind = new Dictionary<ModuleKind, IModuleLoader>();
        foreach (var loader in loaders ?? throw new ArgumentNullException(nameof(loaders)))
        {
            if (!loadersByKind.TryAdd(loader.Kind, loader))
            {
                throw new ModuleException(
                    ModuleErrorCodes.InvalidDescriptor,
                    $"模块加载器重复：{loader.Kind}");
            }
        }

        _loaders = loadersByKind;
        _leases.Changed += OnLeaseChanged;

        _entries = registry.All.ToDictionary(
            descriptor => descriptor.Id,
            descriptor => new ModuleEntry(descriptor),
            StringComparer.Ordinal);

        foreach (var entry in _entries.Values)
        {
            if (_stateStore.IsDisabled(entry.Descriptor.Id))
            {
                entry.State = ModuleState.Disabled;
            }
        }
    }

    public event EventHandler<ModuleStateChangedEventArgs>? StateChanged;

    public IReadOnlyList<ModuleDescriptor> Modules => _registry.All;

    public IReadOnlyList<RegisteredContribution> Contributions => _contributions.Snapshot();

    public ModuleState GetState(string moduleId)
    {
        var entry = FindEntry(moduleId);
        lock (_stateLock)
        {
            return entry.State;
        }
    }

    public bool TryGetActiveModule(string moduleId, out IModule? instance)
    {
        instance = null;
        if (!_entries.TryGetValue(moduleId, out var entry))
        {
            return false;
        }

        lock (_stateLock)
        {
            if (entry.State != ModuleState.Active || entry.Module is null)
            {
                return false;
            }

            instance = entry.Module;
            return true;
        }
    }

    private ModuleEntry FindEntry(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        return _entries.TryGetValue(moduleId, out var entry)
            ? entry
            : throw new ModuleException(
                ModuleErrorCodes.NotFound,
                $"模块不存在：{moduleId}");
    }

    private void SetState(ModuleEntry entry, ModuleState state)
    {
        ModuleState oldState;
        lock (_stateLock)
        {
            oldState = entry.State;
            if (oldState == state)
            {
                return;
            }

            entry.State = state;
        }

        try
        {
            StateChanged?.Invoke(this, new ModuleStateChangedEventArgs(entry.Descriptor.Id, oldState, state));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "模块状态事件处理失败：{ModuleId}", entry.Descriptor.Id);
        }
    }

    private sealed class ModuleEntry
    {
        public ModuleEntry(ModuleDescriptor descriptor)
        {
            Descriptor = descriptor;
            State = ModuleState.Registered;
        }

        public ModuleDescriptor Descriptor { get; }

        public ModuleState State { get; set; }

        public IModule? Module { get; set; }

        public IModuleContext? Context { get; set; }

        public WeakReference? Probe { get; set; }

        public List<string> DependencyLeaseIds { get; } = new();

        public string? LastErrorCode { get; set; }

        public string? LastErrorMessage { get; set; }
    }
}
