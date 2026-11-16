using Lp.Abstractions.Modules;
using Lp.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lp.Modularity;

/// <summary>模块生命周期编排：按依赖激活、租约保护、安全卸载和状态持久化。</summary>
public sealed class ModuleManager : IModuleManager, IAsyncDisposable, IDisposable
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

    public async ValueTask ActivateAsync(
        string moduleId,
        ActivationEvent activation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(activation);
        FindEntry(moduleId);
        await _scheduler
            .RunAsync(
                "activate:" + moduleId,
                token => ActivateSerializedAsync(moduleId, activation, token),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask ActivateEventAsync(
        ActivationEvent activation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(activation);
        var targets = _registry.All
            .Where(descriptor => descriptor.Activation.Any(item =>
                string.Equals(item.Key, activation.Key, StringComparison.OrdinalIgnoreCase)))
            .Select(descriptor => descriptor.Id)
            .ToHashSet(StringComparer.Ordinal);

        if (targets.Count == 0)
        {
            return;
        }

        foreach (var moduleId in BuildOrder().Where(targets.Contains))
        {
            await ActivateAsync(moduleId, activation, cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask ActivateStartupAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        if (_options.Runtime == ModuleRuntime.Legacy)
        {
            // 回退通道：只保留容器注册的服务，不激活任何模块。
            // 诊断/排障时把 LP_MODULES_RUNTIME=legacy，不必回滚二进制。
            _logger.LogWarning(
                "modules.runtime=legacy：已跳过模块启动激活（{Count} 个模块保持 Registered）",
                _entries.Count);
            return;
        }

        var plan = _graph.Build();
        foreach (var error in plan.Errors)
        {
            if (_entries.TryGetValue(error.ModuleId, out var failed))
            {
                SetState(failed, ModuleState.Faulted);
                _health.RecordFailure(error.ModuleId, error.Code);
            }

            _logger.LogWarning("模块图校验失败：{Code} {Message}", error.Code, error.Message);
        }

        var startup = _registry.All
            .Where(descriptor => descriptor.Activation.Any(item => item.Kind == ActivationKind.Startup))
            .Select(descriptor => descriptor.Id)
            .ToHashSet(StringComparer.Ordinal);

        var failures = new List<Exception>();
        foreach (var moduleId in plan.Ordered.Where(startup.Contains))
        {
            try
            {
                await ActivateAsync(moduleId, ActivationEvent.Startup, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add(exception);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("启动期模块激活失败。", failures);
        }
    }

    public async ValueTask<IModuleLease> AcquireAsync(
        string moduleId,
        string ownerId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(ownerId);
        FindEntry(moduleId);
        await ActivateAsync(moduleId, ActivationEvent.OnDemand, cancellationToken).ConfigureAwait(false);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entry = FindEntry(moduleId);
            lock (_stateLock)
            {
                if (entry.State != ModuleState.Active)
                {
                    throw new ModuleException(
                        ModuleErrorCodes.ActivationFailed,
                        $"模块 {moduleId} 未处于活动状态，无法签发租约");
                }
            }

            _leases.Acquire(moduleId, ownerId);
            return new ModuleLease(_leases, moduleId, ownerId);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DeactivateAsync(string moduleId, CancellationToken cancellationToken)
    {
        var entry = FindEntry(moduleId);
        if (entry.Descriptor.UnloadPolicy == ModuleUnloadPolicy.Never)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await DeactivateLockedAsync(moduleId, honorUnloadPolicy: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        await ProbeUnloadAsync(entry).ConfigureAwait(false);
    }

    public async ValueTask SetEnabledAsync(
        string moduleId,
        bool enabled,
        CancellationToken cancellationToken)
    {
        var entry = FindEntry(moduleId);
        var probe = false;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (enabled)
            {
                _stateStore.SetDisabled(moduleId, false);
                _health.Reset(moduleId);
                lock (_stateLock)
                {
                    entry.LastErrorCode = null;
                    entry.LastErrorMessage = null;
                }

                if (entry.State == ModuleState.Disabled)
                {
                    SetState(entry, ModuleState.Registered);
                }

                return;
            }

            if (entry.State is ModuleState.Active or ModuleState.Faulted)
            {
                await DeactivateLockedAsync(moduleId, honorUnloadPolicy: false, cancellationToken).ConfigureAwait(false);
                probe = true;
            }

            _stateStore.SetDisabled(moduleId, true);
            SetState(entry, ModuleState.Disabled);
        }
        finally
        {
            _gate.Release();
        }

        if (probe)
        {
            await ProbeUnloadAsync(entry).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        CancelAllIdleTimers();
        _leases.Changed -= OnLeaseChanged;

        var plan = _graph.Build();
        foreach (var moduleId in plan.Ordered.AsEnumerable().Reverse())
        {
            try
            {
                await DeactivateForShutdownAsync(moduleId).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "关闭模块失败：{ModuleId}", moduleId);
            }
        }

        _gate.Dispose();
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private async Task DeactivateForShutdownAsync(string moduleId)
    {
        await _gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await DeactivateLockedAsync(moduleId, honorUnloadPolicy: false, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ActivateSerializedAsync(
        string moduleId,
        ActivationEvent activation,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ActivateLockedAsync(
                    moduleId,
                    activation,
                    new HashSet<string>(StringComparer.Ordinal),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ActivateLockedAsync(
        string moduleId,
        ActivationEvent activation,
        HashSet<string> stack,
        CancellationToken cancellationToken)
    {
        var entry = FindEntry(moduleId);
        lock (_stateLock)
        {
            if (entry.State == ModuleState.Active)
            {
                return;
            }

            if (entry.State == ModuleState.Disabled)
            {
                throw new ModuleException(
                    ModuleErrorCodes.Disabled,
                    $"模块 {moduleId} 已被禁用");
            }
        }

        if (!stack.Add(moduleId))
        {
            throw new ModuleException(
                ModuleErrorCodes.DependencyCycle,
                $"模块依赖存在循环：{string.Join(" -> ", stack)} -> {moduleId}");
        }

        var previousState = GetState(moduleId);
        var dependencyLeaseIds = new List<string>();
        IModule? module = null;
        ModuleContext? context = null;
        IModuleLoader? loader = null;
        try
        {
            foreach (var dependency in entry.Descriptor.Dependencies)
            {
                if (!_entries.TryGetValue(dependency.Id, out var dependencyEntry))
                {
                    if (dependency.Optional)
                    {
                        continue;
                    }

                    throw new ModuleException(
                        ModuleErrorCodes.MissingDependency,
                        $"模块 {moduleId} 缺少必选依赖：{dependency.Id}");
                }

                if (GetState(dependency.Id) == ModuleState.Disabled)
                {
                    if (dependency.Optional)
                    {
                        continue;
                    }

                    throw new ModuleException(
                        ModuleErrorCodes.Disabled,
                        $"模块 {moduleId} 的依赖 {dependency.Id} 已被禁用");
                }

                try
                {
                    await ActivateLockedAsync(
                            dependency.Id,
                            ActivationEvent.OnDemand,
                            stack,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (Exception exception) when (dependency.Optional)
                {
                    _logger.LogWarning(
                        exception,
                        "可选依赖激活失败：{ModuleId} -> {DependencyId}",
                        moduleId,
                        dependency.Id);
                    continue;
                }

                if (GetState(dependency.Id) == ModuleState.Active)
                {
                    _leases.Acquire(dependency.Id, "module:" + moduleId);
                    dependencyLeaseIds.Add(dependency.Id);
                }
            }

            if (!_loaders.TryGetValue(entry.Descriptor.Kind, out loader))
            {
                throw new ModuleException(
                    ModuleErrorCodes.LoaderMissing,
                    $"没有适用于 {entry.Descriptor.Kind} 的模块加载器：{moduleId}");
            }

            SetState(entry, ModuleState.Activating);
            _logger.LogInformation(
                "激活模块 {ModuleId}（{Activation}）",
                moduleId,
                activation.Key);

            module = await loader.LoadAsync(entry.Descriptor, cancellationToken).ConfigureAwait(false);
            if (!string.Equals(module.Descriptor.Id, moduleId, StringComparison.Ordinal))
            {
                throw new ModuleException(
                    ModuleErrorCodes.ContractMismatch,
                    $"模块加载结果 id 不匹配：期望 {moduleId}，实际 {module.Descriptor.Id}");
            }

            context = new ModuleContext(
                entry.Descriptor,
                _services,
                _contributions,
                new ModuleLogger(_loggerFactory.CreateLogger("Module." + moduleId)));

            lock (_stateLock)
            {
                entry.Module = module;
                entry.Context = context;
                entry.Probe = new WeakReference(module);
                entry.LastErrorCode = null;
                entry.LastErrorMessage = null;
            }

            await module.InitializeAsync(context, cancellationToken).ConfigureAwait(false);
            lock (_stateLock)
            {
                entry.DependencyLeaseIds.Clear();
                entry.DependencyLeaseIds.AddRange(dependencyLeaseIds);
            }

            _health.RecordSuccess(moduleId);
            SetState(entry, ModuleState.Active);
            UpdateIdleTimer(entry);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await CleanupFailedAsync(moduleId, loader, module, cancellationToken).ConfigureAwait(false);
            ReleaseLeases(moduleId, dependencyLeaseIds);
            SetState(entry, previousState);
            throw;
        }
        catch (Exception exception)
        {
            await CleanupFailedAsync(moduleId, loader, module, CancellationToken.None).ConfigureAwait(false);
            ReleaseLeases(moduleId, dependencyLeaseIds);
            lock (_stateLock)
            {
                entry.LastErrorCode = exception is ModuleException moduleException
                    ? moduleException.Code
                    : ModuleErrorCodes.ActivationFailed;
                entry.LastErrorMessage = exception.Message;
            }

            var reportId = _reporter?.Report(exception, new ErrorContext
            {
                Source = ErrorSource.Module,
                ModuleId = moduleId,
                ComponentId = "ModuleManager",
                Operation = activation.Key,
            });

            var shouldDisable = _health.RecordFailure(moduleId, ModuleErrorCodes.ActivationFailed);
            SetState(entry, ModuleState.Faulted);
            if (shouldDisable && entry.Descriptor.Kind == ModuleKind.Plugin)
            {
                // 插件“被禁用”的持久化真相归插件宿主（plugin-state.json）；内核这边只做
                // 本次会话内的熔断，写第二份状态会让重启后内核与宿主互相打脸。
                SetState(entry, ModuleState.Disabled);
            }

            if (exception is ModuleException)
            {
                AttachReportId(exception, reportId);
                throw;
            }

            var wrapped = new ModuleException(
                ModuleErrorCodes.ActivationFailed,
                $"模块 {moduleId} 激活失败：{exception.Message}",
                exception);
            AttachReportId(wrapped, reportId);
            throw wrapped;
        }
        finally
        {
            stack.Remove(moduleId);
        }
    }

    private async Task DeactivateLockedAsync(
        string moduleId,
        bool honorUnloadPolicy,
        CancellationToken cancellationToken)
    {
        var entry = FindEntry(moduleId);
        if (honorUnloadPolicy && entry.Descriptor.UnloadPolicy == ModuleUnloadPolicy.Never)
        {
            return;
        }

        CancelIdleTimer(moduleId);
        var state = GetState(moduleId);
        if (state is ModuleState.Unloaded or ModuleState.Registered or ModuleState.Disabled)
        {
            return;
        }

        var activeDependents = _graph.GetDependents(moduleId)
            .Where(dependentId =>
                _entries.TryGetValue(dependentId, out var dependent) &&
                GetState(dependentId) is ModuleState.Active or ModuleState.Activating)
            .ToArray();
        if (activeDependents.Length > 0)
        {
            throw new ModuleException(
                ModuleErrorCodes.ActiveDependents,
                $"模块 {moduleId} 仍被活动模块依赖：{string.Join(", ", activeDependents)}");
        }

        var leaseCount = _leases.Count(moduleId);
        if (leaseCount > 0)
        {
            throw new ModuleException(
                ModuleErrorCodes.Leased,
                $"模块 {moduleId} 仍有 {leaseCount} 个租约：{string.Join(", ", _leases.GetOwners(moduleId))}");
        }

        SetState(entry, ModuleState.Quiescing);
        IModule? module;
        lock (_stateLock)
        {
            module = entry.Module;
        }

        if (state == ModuleState.Active && module is not null)
        {
            SetState(entry, ModuleState.Unloading);
            await TryShutdownAsync(module, cancellationToken).ConfigureAwait(false);
        }

        _contributions.Detach(moduleId);
        try
        {
            if (_loaders.TryGetValue(entry.Descriptor.Kind, out var loader))
            {
                loader.Detach(moduleId);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "模块加载器分离失败：{ModuleId}", moduleId);
        }

        List<string> dependencyLeases;
        lock (_stateLock)
        {
            dependencyLeases = entry.DependencyLeaseIds.ToList();
            entry.DependencyLeaseIds.Clear();
            entry.Module = null;
            entry.Context = null;
        }

        ReleaseLeases(moduleId, dependencyLeases);
        _health.RecordSuccess(moduleId);
        SetState(entry, ModuleState.Unloaded);
    }

    /// <summary>
    /// 卸载后弱引用探针：外部模块仍被持有只记 MOD006，不改变卸载结果，也不向调用方抛错。
    /// 内置模块可能被组合根或测试工厂长期持有，不做回收判定。
    /// </summary>
    private async Task ProbeUnloadAsync(ModuleEntry entry)
    {
        WeakReference? probe;
        lock (_stateLock)
        {
            probe = entry.Probe;
            entry.Probe = null;
        }

        if (entry.Descriptor.Kind == ModuleKind.Builtin ||
            GetState(entry.Descriptor.Id) != ModuleState.Unloaded ||
            probe is null)
        {
            return;
        }

        try
        {
            for (var attempt = 0; attempt < 10 && probe.IsAlive; attempt++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(10).ConfigureAwait(false);
            }

            if (!probe.IsAlive)
            {
                return;
            }

            _health.RecordFailure(entry.Descriptor.Id, ModuleErrorCodes.ActivationFailed);
            _logger.LogWarning("MOD006 模块卸载后仍被引用：{ModuleId}", entry.Descriptor.Id);
            var exception = new ModuleException(
                ModuleErrorCodes.ActivationFailed,
                $"模块 {entry.Descriptor.Id} 卸载后仍被引用");
            _reporter?.Report(exception, new ErrorContext
            {
                Source = ErrorSource.Module,
                ModuleId = entry.Descriptor.Id,
                ComponentId = "ModuleManager",
                Operation = "UnloadProbe",
            });
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "模块卸载探针异常：{ModuleId}", entry.Descriptor.Id);
        }
    }

    private void OnLeaseChanged(string moduleId)
    {
        if (Volatile.Read(ref _disposed) != 0 || !_entries.TryGetValue(moduleId, out var entry))
        {
            return;
        }

        UpdateIdleTimer(entry);
    }

    private void UpdateIdleTimer(ModuleEntry entry)
    {
        if (entry.Descriptor.UnloadPolicy != ModuleUnloadPolicy.Idle)
        {
            CancelIdleTimer(entry.Descriptor.Id);
            return;
        }

        lock (_stateLock)
        {
            if (entry.State != ModuleState.Active)
            {
                CancelIdleTimer(entry.Descriptor.Id);
                return;
            }
        }

        if (_leases.Count(entry.Descriptor.Id) > 0)
        {
            CancelIdleTimer(entry.Descriptor.Id);
            return;
        }

        ScheduleIdleUnload(entry);
    }

    private void ScheduleIdleUnload(ModuleEntry entry)
    {
        if (Volatile.Read(ref _disposed) != 0 || _options.IdleTimeout <= TimeSpan.Zero)
        {
            return;
        }

        var timer = new IdleTimer();
        IdleTimer? previous;
        lock (_idleGate)
        {
            _idleTimers.Remove(entry.Descriptor.Id, out previous);
            _idleTimers[entry.Descriptor.Id] = timer;
        }

        previous?.Dispose();
        _ = RunIdleUnloadAsync(entry.Descriptor.Id, timer);
    }

    private async Task RunIdleUnloadAsync(string moduleId, IdleTimer timer)
    {
        try
        {
            await Task.Delay(_options.IdleTimeout, timer.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_idleGate)
        {
            if (!_idleTimers.TryGetValue(moduleId, out var current) ||
                !ReferenceEquals(current, timer))
            {
                return;
            }

            _idleTimers.Remove(moduleId);
        }

        timer.Dispose();
        try
        {
            await DeactivateAsync(moduleId, CancellationToken.None).ConfigureAwait(false);
        }
        catch (ModuleException exception) when (exception.Code is
            ModuleErrorCodes.Leased or ModuleErrorCodes.ActiveDependents)
        {
            // 计时期限内又出现租约或依赖方；后续租约变化会重新计时。
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "空闲卸载模块失败：{ModuleId}", moduleId);
        }
    }

    private void CancelIdleTimer(string moduleId)
    {
        IdleTimer? timer = null;
        lock (_idleGate)
        {
            _idleTimers.Remove(moduleId, out timer);
        }

        timer?.Dispose();
    }

    private void CancelAllIdleTimers()
    {
        IdleTimer[] timers;
        lock (_idleGate)
        {
            timers = _idleTimers.Values.ToArray();
            _idleTimers.Clear();
        }

        foreach (var timer in timers)
        {
            timer.Dispose();
        }
    }

    private async Task TryShutdownAsync(IModule module, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.ShutdownTimeout);
        try
        {
            await module.ShutdownAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("模块关闭超时：{ModuleId}", module.Descriptor.Id);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "模块关闭异常：{ModuleId}", module.Descriptor.Id);
        }
    }

    private async Task CleanupFailedAsync(
        string moduleId,
        IModuleLoader? loader,
        IModule? module,
        CancellationToken cancellationToken)
    {
        if (module is not null)
        {
            try
            {
                await TryShutdownAsync(module, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "清理失败模块异常：{ModuleId}", moduleId);
            }
        }

        _contributions.Detach(moduleId);
        try
        {
            loader?.Detach(moduleId);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "清理失败模块加载器异常：{ModuleId}", moduleId);
        }

        if (_entries.TryGetValue(moduleId, out var entry))
        {
            lock (_stateLock)
            {
                entry.Module = null;
                entry.Context = null;
                entry.Probe = null;
            }
        }
    }

    private static void AttachReportId(Exception exception, string? reportId)
    {
        if (!string.IsNullOrEmpty(reportId) &&
            !string.Equals(reportId, "--------", StringComparison.Ordinal))
        {
            exception.Data["ReportId"] = reportId;
        }
    }

    private void ReleaseLeases(string moduleId, IReadOnlyList<string> dependencyLeaseIds)
    {
        foreach (var dependencyId in dependencyLeaseIds)
        {
            try
            {
                _leases.Release(dependencyId, "module:" + moduleId);
            }
            catch (ModuleException exception)
            {
                _logger.LogWarning(exception, "释放模块依赖租约失败：{ModuleId} -> {DependencyId}", moduleId, dependencyId);
            }
        }
    }

    private IEnumerable<string> BuildOrder()
    {
        var plan = _graph.Build();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var moduleId in plan.Ordered)
        {
            if (seen.Add(moduleId))
            {
                yield return moduleId;
            }
        }

        foreach (var descriptor in _registry.All.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            if (seen.Add(descriptor.Id))
            {
                yield return descriptor.Id;
            }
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

    private sealed class IdleTimer : IDisposable
    {
        private readonly CancellationTokenSource _source = new();
        private int _disposed;

        public CancellationToken Token => _source.Token;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _source.Cancel();
            _source.Dispose();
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
