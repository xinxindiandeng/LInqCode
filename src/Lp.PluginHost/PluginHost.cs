using Lp.Abstractions.Modules;
using Lp.Abstractions.Plugins;
using Lp.Diagnostics.ErrorReporting;
using Lp.Extensibility;
using Lp.PluginHost.Discovery;
using Lp.PluginHost.Loading;
using Lp.PluginHost.Modules;
using Lp.PluginHost.Permissions;
using Microsoft.Extensions.Logging;

namespace Lp.PluginHost;

/// <summary>
/// 插件宿主：发现、加载、权限征询、熔断、禁用与卸载。
/// 同时实现 IPluginManager，供 UI 通过 Abstractions 契约使用；
/// 并实现 <see cref="IPluginActivationSurface"/>，供模块内核驱动激活与挂起。
/// </summary>
public sealed class PluginHost : IPluginHost, IPluginManager, IPluginActivationSurface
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

    public Task<PluginLoadReport> LoadAllAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return Task.FromResult(PluginLoadReport.Empty);
        }

        Task<PluginLoadReport> task;
        lock (_gate)
        {
            if (_loaded)
            {
                // 全部成功之前不置位 _loaded：失败（或调用方取消后重试）必须还能重新加载。
                return Task.FromResult(CreateReportLocked());
            }

            // 用 Task.Run 队列化启动：LoadAllCoreAsync 的同步段（CreateEnvironment + 发现，
            // 含目录枚举与逐插件体积/签名校验的磁盘 IO）不再在 _gate 锁内、也不在调用方
            // 线程（可能是 UI 线程）上执行；锁只包住单飞置位本身。
            task = _loadTask ??= Task.Run(LoadAllCoreAsync);
        }

        return cancellationToken.CanBeCanceled ? task.WaitAsync(cancellationToken) : task;
    }

    private async Task<PluginLoadReport> LoadAllCoreAsync()
    {
        var addedHandles = new List<PluginHandle>();
        var addedInvalid = new List<PluginDescriptor>();
        try
        {
            var environment = CreateEnvironment();
            var discovered = PluginDiscovery.Discover(
                _options.PluginRoots,
                environment,
                _options.DiscoveryCache);
            var results = new List<PluginLoadResult>();
            var handles = new List<PluginHandle>();
            var loadable = new List<PluginHandle>();

            foreach (var item in discovered)
            {
                if (!item.IsValid)
                {
                    var descriptor = ToRejectedDescriptor(item);
                    lock (_gate)
                    {
                        _invalid.Add(descriptor);
                    }

                    addedInvalid.Add(descriptor);
                    results.Add(new PluginLoadResult(
                        descriptor.Id,
                        false,
                        PluginState.Rejected,
                        item.ErrorCode,
                        item.ErrorMessage));
                    continue;
                }

                var manifest = item.Manifest!;
                var handle = new PluginHandle(item.Directory, manifest);
                addedHandles.Add(handle);
                handles.Add(handle);
                AddHandle(handle);

                if (_unloaded.Contains(manifest.Id))
                {
                    handle.State = PluginState.Unloaded;
                    continue;
                }

                if (_stateStore.IsDisabled(manifest.Id))
                {
                    handle.State = PluginState.Disabled;
                    continue;
                }

                if (manifest.IsLazy)
                {
                    // 清单已声明贡献，但程序集不加载；首次命令调用时再激活。
                    handle.State = PluginState.Registered;
                    _logger?.LogInformation("插件已注册（延迟激活）：{PluginId}", manifest.Id);
                    continue;
                }

                if (manifest.ManifestVersion < PluginManifest.CurrentManifestVersion)
                {
                    _logger?.LogInformation(
                        "插件清单为 v1，按 onStartup 兼容加载：{PluginId}",
                        manifest.Id);
                }

                loadable.Add(handle);
            }

            var plan = BuildDependencyPlan(handles);
            foreach (var pair in plan.Errors)
            {
                if (TryGetHandle(pair.Key, out var handle) &&
                    handle.State is not (PluginState.Disabled or PluginState.Unloaded))
                {
                    Fault(handle, PluginErrorCodes.Dependency, pair.Value);
                }
            }

            foreach (var handle in plan.Ordered)
            {
                if (!loadable.Contains(handle) || handle.State == PluginState.Faulted)
                {
                    continue;
                }

                // 走同一把单飞门：模块内核可能同时请求同一插件的激活，
                // 两条路径必须共享一次加载，不能各自创建加载上下文。
                results.Add(await EnsureActiveAsync(handle, CancellationToken.None).ConfigureAwait(false));
            }

            foreach (var handle in handles)
            {
                if (!results.Any(result => string.Equals(result.PluginId, handle.Manifest.Id, StringComparison.Ordinal)))
                {
                    results.Add(Result(handle));
                }
            }

            lock (_gate)
            {
                _loaded = true;
                _loadTask = null;
            }

            RaiseChanged();
            return new PluginLoadReport(results);
        }
        catch
        {
            // 加载中途失败：把本次注册的句柄和拒绝项全部回滚，下次调用可以干净重试。
            await RollbackAsync(addedHandles).ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var descriptor in addedInvalid)
                {
                    _invalid.Remove(descriptor);
                }

                _loadTask = null;
            }

            throw;
        }
    }

    private PluginLoadReport CreateReportLocked() =>
        new(_handles.Values
            .Select(handle => new PluginLoadResult(
                handle.Manifest.Id,
                handle.State == PluginState.Active,
                handle.State,
                handle.ErrorCode,
                handle.ErrorMessage))
            .ToArray());

    /// <summary>
    /// 插件依赖：版本范围在插件层校验（内核不知道插件版本语义），
    /// 拓扑排序与循环检测直接复用内核的 <see cref="ModuleGraph"/>，避免两份算法漂移。
    /// </summary>
    private static PluginDependencyPlan BuildDependencyPlan(IReadOnlyList<PluginHandle> handles)
    {
        var byId = handles.ToDictionary(handle => handle.Manifest.Id, StringComparer.Ordinal);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var descriptors = new List<ModuleDescriptor>(handles.Count);

        foreach (var handle in handles)
        {
            var manifest = handle.Manifest;
            var dependencies = new List<ModuleDependency>();

            foreach (var dependency in manifest.Dependencies)
            {
                if (!byId.TryGetValue(dependency.Id, out var target))
                {
                    errors[manifest.Id] = $"依赖插件缺失：{dependency.Id} {dependency.VersionRange}";
                    continue;
                }

                if (!PluginVersionRange.TryParse(dependency.VersionRange, out var range) ||
                    !range.IsSatisfiedBy(ParseVersion(target.Manifest.Version)))
                {
                    errors[manifest.Id] =
                        $"依赖版本不满足：{dependency.Id} 需要 {dependency.VersionRange}，实际 {target.Manifest.Version}";
                    continue;
                }

                dependencies.Add(new ModuleDependency(dependency.Id, dependency.VersionRange));
            }

            descriptors.Add(new ModuleDescriptor(
                manifest.Id,
                manifest.Name,
                manifest.Version,
                manifest.ApiVersion,
                ModuleKind.Plugin,
                ModuleUnloadPolicy.Manual,
                Array.Empty<ActivationEvent>(),
                Array.Empty<ModuleContribution>(),
                dependencies));
        }

        var graph = new ModuleGraph(descriptors).Build();
        foreach (var error in graph.Errors)
        {
            if (errors.ContainsKey(error.ModuleId))
            {
                continue;
            }

            // 内核报的是模块码（MOD003），插件对外仍用 PLG012 + 插件口径的措辞。
            errors[error.ModuleId] = error.Code == ModuleErrorCodes.DependencyCycle
                ? $"插件依赖存在循环：{error.ModuleId}"
                : error.Message;
        }

        // 版本范围失败的内核并不知道，需要自己把失败传给下游依赖者。
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var descriptor in descriptors)
            {
                if (errors.ContainsKey(descriptor.Id))
                {
                    continue;
                }

                var broken = descriptor.Dependencies.FirstOrDefault(dependency => errors.ContainsKey(dependency.Id));
                if (broken is null)
                {
                    continue;
                }

                errors[descriptor.Id] = $"依赖 {broken.Id} 无法加载：{errors[broken.Id]}";
                changed = true;
            }
        }

        return new PluginDependencyPlan(
            graph.Ordered
                .Where(id => !errors.ContainsKey(id))
                .Select(id => byId[id])
                .ToArray(),
            errors);
    }

    private static Version ParseVersion(string version) =>
        Version.TryParse(version, out var parsed) ? parsed : new Version(0, 0, 0);

    private async Task RollbackAsync(IReadOnlyList<PluginHandle> handles)
    {
        foreach (var handle in handles)
        {
            if (handle.State == PluginState.Active)
            {
                try
                {
                    await ShutdownActiveAsync(handle, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "回滚插件加载失败：{PluginId}", handle.Manifest.Id);
                }
            }

            await DetachAsync(handle, probeCollection: false).ConfigureAwait(false);
            _contributions.Detach(handle.Manifest.Id);
            lock (_gate)
            {
                _handles.Remove(handle.Manifest.Id);
            }
        }
    }

    public async Task<PluginLoadResult> LoadAsync(string pluginDirectory, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginDirectory);
        _options.DiscoveryCache?.Invalidate(pluginDirectory);
        var item = PluginDiscovery.Inspect(pluginDirectory, CreateEnvironment());
        if (!item.IsValid)
        {
            return new PluginLoadResult(
                item.Id ?? Path.GetFileName(pluginDirectory),
                false,
                PluginState.Rejected,
                item.ErrorCode,
                item.ErrorMessage);
        }

        var manifest = item.Manifest!;
        if (TryGetHandle(manifest.Id, out var existing))
        {
            return Result(existing);
        }

        var handle = new PluginHandle(item.Directory, manifest);
        var result = await EnsureActiveAsync(handle, cancellationToken).ConfigureAwait(false);
        AddHandle(handle);
        RaiseChanged();
        return result;
    }

    public async Task EnableAsync(string pluginId, CancellationToken cancellationToken)
    {
        var handle = GetHandle(pluginId);
        if (handle.State is not (PluginState.Faulted or PluginState.Disabled))
        {
            throw new InvalidOperationException($"插件当前状态不允许启用：{pluginId}（{handle.State}）");
        }

        _health.Reset(pluginId);
        _stateStore.SetDisabled(pluginId, false);
        handle.ErrorCode = null;
        handle.ErrorMessage = null;

        var result = await LoadHandleAsync(handle, cancellationToken).ConfigureAwait(false);
        RaiseChanged();
        if (!result.Success)
        {
            throw new PluginLoadException(
                result.ErrorCode ?? PluginErrorCodes.InitializeFailed,
                result.ErrorMessage ?? $"插件启用失败：{pluginId}");
        }
    }

    public async Task DisableAsync(string pluginId, CancellationToken cancellationToken)
    {
        var handle = GetHandle(pluginId);
        if (handle.State is PluginState.Disabled)
        {
            return;
        }

        if (handle.State is not (PluginState.Active or PluginState.Faulted or PluginState.Registered))
        {
            throw new InvalidOperationException($"插件当前状态不允许禁用：{pluginId}（{handle.State}）");
        }

        if (handle.State == PluginState.Active)
        {
            await ShutdownActiveAsync(handle, cancellationToken).ConfigureAwait(false);
            await DetachAsync(handle, probeCollection: false).ConfigureAwait(false);
        }

        handle.State = PluginState.Disabled;
        _stateStore.SetDisabled(pluginId, true);
        RaiseChanged();
    }

    public async Task UnloadAsync(string pluginId, CancellationToken cancellationToken)
    {
        var handle = GetHandle(pluginId);
        if (handle.State == PluginState.Unloaded)
        {
            return;
        }

        if (handle.State is not (PluginState.Active or PluginState.Faulted or PluginState.Disabled or PluginState.Registered))
        {
            throw new InvalidOperationException($"插件当前状态不允许卸载：{pluginId}（{handle.State}）");
        }

        if (handle.State == PluginState.Active)
        {
            await ShutdownActiveAsync(handle, cancellationToken).ConfigureAwait(false);
        }

        await DetachAsync(handle, probeCollection: true).ConfigureAwait(false);
        handle.State = PluginState.Unloaded;
        _unloaded.Add(pluginId);
        RaiseChanged();
    }

    /// <summary>
    /// 模块内核驱动激活：只把插件拉起来，不写任何持久化状态。
    /// 内核可能早于 <see cref="LoadAllAsync"/> 调到，所以缺句柄时共用同一次全量发现，
    /// 避免同一插件被创建两个加载上下文。
    /// </summary>
    public async Task<PluginLoadResult> ActivateForModuleAsync(
        string pluginId,
        string? pluginDirectory,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginId);

        if (!TryGetHandle(pluginId, out var handle))
        {
            await LoadAllAsync(cancellationToken).ConfigureAwait(false);
            if (!TryGetHandle(pluginId, out handle))
            {
                var reason = string.IsNullOrWhiteSpace(pluginDirectory)
                    ? "插件未被发现"
                    : $"插件未被发现（目录 {pluginDirectory}）";
                return new PluginLoadResult(
                    pluginId,
                    false,
                    PluginState.Discovered,
                    PluginErrorCodes.EntryMissing,
                    reason);
            }
        }

        switch (handle.State)
        {
            case PluginState.Active:
                return Result(handle);
            case PluginState.Disabled:
                return new PluginLoadResult(
                    pluginId, false, PluginState.Disabled, null, "插件已被用户禁用");
            case PluginState.Unloaded:
                return new PluginLoadResult(
                    pluginId, false, PluginState.Unloaded, null, "插件已被卸载，重启后可用");
            case PluginState.Faulted:
                return new PluginLoadResult(
                    pluginId,
                    false,
                    PluginState.Faulted,
                    handle.ErrorCode ?? PluginErrorCodes.InitializeFailed,
                    handle.ErrorMessage ?? "插件处于故障状态");
        }

        var result = await EnsureActiveAsync(handle, cancellationToken).ConfigureAwait(false);

        // 运行时命令只有激活后才知道，贡献表要跟着刷一次。
        RaiseChanged();
        return result;
    }

    /// <summary>
    /// 模块内核卸载 → 插件退回 Registered（可再次激活）。
    /// 与 <see cref="UnloadAsync"/> 的差别只有一条：不把插件记为“本次运行内不可再加载”。
    /// </summary>
    public async Task SuspendForModuleAsync(string pluginId, CancellationToken cancellationToken)
    {
        var handle = GetHandle(pluginId);
        switch (handle.State)
        {
            case PluginState.Disabled or PluginState.Unloaded:
                // 终态由用户意图决定，内核卸载不能把它改回来。
                return;
            case PluginState.Active:
                await ShutdownActiveAsync(handle, cancellationToken).ConfigureAwait(false);
                await DetachAsync(handle, probeCollection: true).ConfigureAwait(false);
                handle.State = PluginState.Registered;
                handle.ErrorCode = null;
                handle.ErrorMessage = null;
                RaiseChanged();
                return;
            default:
                return;
        }
    }

    public async Task ExecuteCommandAsync(
        string commandId,
        PluginCommandInvocation invocation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        var owner = FindCommandOwner(commandId);
        if (owner is not null)
        {
            switch (owner.State)
            {
                case PluginState.Disabled:
                    throw new InvalidOperationException($"插件已禁用：{owner.Manifest.Id}");
                case PluginState.Unloaded:
                    throw new InvalidOperationException($"插件已卸载：{owner.Manifest.Id}");
                case PluginState.Faulted:
                    throw new PluginLoadException(
                        owner.ErrorCode ?? PluginErrorCodes.InitializeFailed,
                        owner.ErrorMessage ?? $"插件不可用：{owner.Manifest.Id}");
            }

            if (owner.State != PluginState.Active)
            {
                var activation = await EnsureActiveAsync(owner, cancellationToken).ConfigureAwait(false);
                if (!activation.Success)
                {
                    RaiseChanged();
                    throw new PluginLoadException(
                        activation.ErrorCode ?? PluginErrorCodes.InitializeFailed,
                        activation.ErrorMessage ?? $"插件激活失败：{owner.Manifest.Id}");
                }

                // 激活后运行时命令才存在，贡献表要跟着刷新一次。
                RaiseChanged();
            }
        }

        if (!_registry.TryGetCommand(commandId, out var pluginId, out var command))
        {
            if (owner is not null)
            {
                throw new PluginLoadException(
                    PluginErrorCodes.DescriptorMismatch,
                    $"插件命令与清单贡献不一致：{commandId}");
            }

            throw new InvalidOperationException($"插件命令不存在：{commandId}");
        }

        var handle = owner ?? GetHandle(pluginId);
        if (owner is not null && !string.Equals(owner.Manifest.Id, pluginId, StringComparison.Ordinal))
        {
            throw new PluginLoadException(
                PluginErrorCodes.DescriptorMismatch,
                $"命令 {commandId} 归属插件与清单不一致");
        }

        if (handle.State != PluginState.Active)
        {
            throw new InvalidOperationException($"插件未处于活动状态：{handle.Manifest.Id}");
        }

        var context = new PluginCommandContext(
            invocation.CurrentFilePath,
            invocation.CurrentScriptText,
            invocation.ReplaceScriptTextAsync);

        try
        {
            await command.Execute(context, cancellationToken).ConfigureAwait(false);
            _health.Reset(pluginId);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var reportId = _reporter?.Report(ex, new ErrorContext
            {
                Source = ErrorSource.Plugin,
                PluginId = pluginId,
                ComponentId = "Command",
                Operation = commandId,
            });
            if (!string.IsNullOrEmpty(reportId) && !string.Equals(reportId, "--------", StringComparison.Ordinal))
            {
                ex.Data["ReportId"] = reportId;
            }

            _logger?.LogWarning(ex, "插件命令执行失败：{PluginId} {CommandId}", pluginId, commandId);
            if (_health.RecordFailure(pluginId, PluginErrorCodes.InitializeFailed))
            {
                handle.ErrorCode = PluginErrorCodes.DisabledByFailures;
                handle.ErrorMessage = "插件连续失败，已自动禁用";
                await DisableAsync(pluginId, CancellationToken.None).ConfigureAwait(false);
            }

            throw;
        }
    }

    private PluginHandle? FindCommandOwner(string commandId)
    {
        lock (_gate)
        {
            return _handles.Values.FirstOrDefault(handle => handle.Manifest.DeclaresCommand(commandId));
        }
    }

    /// <summary>首次点击激活；同一插件的并发点击共享一次加载。</summary>
    private async Task<PluginLoadResult> EnsureActiveAsync(
        PluginHandle handle,
        CancellationToken cancellationToken)
    {
        Task<PluginLoadResult> task;
        lock (handle.ActivationGate)
        {
            if (handle.State == PluginState.Active)
            {
                return Result(handle);
            }

            task = handle.ActivationTask ??= ActivateCoreAsync(handle);
        }

        try
        {
            return cancellationToken.CanBeCanceled
                ? await task.WaitAsync(cancellationToken).ConfigureAwait(false)
                : await task.ConfigureAwait(false);
        }
        finally
        {
            // 必须在赋值之后清理：激活可能同步完成，写在 ActivateCoreAsync 的 finally 里
            // 会先于 ??= 赋值执行，留下一个永远过期的“已完成任务”，后续激活直接复用旧结果。
            lock (handle.ActivationGate)
            {
                if (ReferenceEquals(handle.ActivationTask, task))
                {
                    handle.ActivationTask = null;
                }
            }
        }
    }

    private async Task<PluginLoadResult> ActivateCoreAsync(PluginHandle handle)
    {
        foreach (var dependency in handle.Manifest.Dependencies)
        {
            if (!TryGetHandle(dependency.Id, out var target))
            {
                return Fault(
                    handle,
                    PluginErrorCodes.Dependency,
                    $"依赖插件缺失：{dependency.Id} {dependency.VersionRange}");
            }

            if (target.State is PluginState.Disabled or PluginState.Unloaded or PluginState.Faulted)
            {
                return Fault(
                    handle,
                    PluginErrorCodes.Dependency,
                    $"依赖插件不可用：{dependency.Id}（{target.State}）");
            }

            var dependencyResult = await EnsureActiveAsync(target, CancellationToken.None).ConfigureAwait(false);
            if (!dependencyResult.Success)
            {
                return Fault(
                    handle,
                    PluginErrorCodes.Dependency,
                    $"依赖 {dependency.Id} 激活失败：{dependencyResult.ErrorMessage}");
            }
        }

        return await LoadHandleAsync(handle, CancellationToken.None).ConfigureAwait(false);
    }

    private static PluginLoadResult Fault(PluginHandle handle, string code, string message)
    {
        handle.State = PluginState.Faulted;
        handle.ErrorCode = code;
        handle.ErrorMessage = message;
        return new PluginLoadResult(handle.Manifest.Id, false, PluginState.Faulted, code, message);
    }

    private async Task ShutdownActiveAsync(PluginHandle handle, CancellationToken cancellationToken)
    {
        var plugin = handle.Plugin;
        var context = handle.Context;
        if (plugin is not null)
        {
            using var timeout = new CancellationTokenSource(_options.ShutdownTimeout);
            try
            {
                await plugin
                    .ShutdownAsync(timeout.Token)
                    .AsTask()
                    .WaitAsync(timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "插件关闭异常：{PluginId}", handle.Manifest.Id);
            }
        }

        try
        {
            context?.Close();
        }
        catch (ObjectDisposedException)
        {
        }

        if (handle.ProcessSession is not null)
        {
            // 进程插件没有 ALC 可卸，停掉子进程并关管道即可；DetachAsync 幂等。
            await _processLoader.DetachAsync(handle.Manifest.Id).ConfigureAwait(false);
            handle.ProcessSession = null;
        }

        _registry.RemovePlugin(handle.Manifest.Id);
    }

    /// <summary>按清单形态分派到进程内加载器或进程加载器。</summary>
    private Task<PluginLoadResult> LoadHandleAsync(PluginHandle handle, CancellationToken cancellationToken) =>
        handle.Manifest.IsProcess
            ? _processLoader.LoadAsync(handle, cancellationToken)
            : _loader.LoadAsync(handle, cancellationToken);

    private async Task DetachAsync(PluginHandle handle, bool probeCollection)
    {
        if (handle.ProcessSession is not null)
        {
            await _processLoader.DetachAsync(handle.Manifest.Id).ConfigureAwait(false);
        }

        var loadContext = handle.LoadContext;
        var probe = handle.Probe;
        handle.ClearReferences();
        try
        {
            loadContext?.Unload();
        }
        catch (InvalidOperationException)
        {
        }

        if (!probeCollection || probe is null)
        {
            return;
        }

        // 与 ModuleManager.ProbeUnloadAsync 对齐：每轮之间让出线程，避免连续 10 轮
        // Gen2 回收 + 终结器等待把 UI 线程卡住。
        for (var attempt = 0; attempt < 10 && probe.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            if (probe.IsAlive)
            {
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        if (probe.IsAlive)
        {
            handle.ErrorCode = PluginErrorCodes.UnloadLeak;
            handle.ErrorMessage = "插件未能完全卸载，将在重启后释放";
            _logger?.LogWarning("PLG015 插件未能完全卸载：{PluginId}", handle.Manifest.Id);
        }
    }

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

    /// <summary>
    /// 把当前所有插件的命令/驱动贡献刷进贡献表。状态一变就整体重建单插件的贡献，
    /// 因此消费方永远看不到“先删后加”的空窗。
    /// </summary>
    private void SyncContributions()
    {
        PluginHandle[] handles;
        lock (_gate)
        {
            handles = _handles.Values.ToArray();
        }

        foreach (var handle in handles)
        {
            var manifest = handle.Manifest;
            var items = new List<RegisteredContribution>();

            if (handle.State is not (PluginState.Unloaded or PluginState.Rejected))
            {
                var available = handle.State is PluginState.Active or PluginState.Registered;
                var declared = manifest.CommandContributions
                    .ToDictionary(contribution => contribution.Id, StringComparer.Ordinal);

                // 激活后运行时命令更准（带默认手势），优先用它。
                foreach (var command in _registry.Commands.Where(item =>
                             string.Equals(item.PluginId, manifest.Id, StringComparison.Ordinal)))
                {
                    declared.TryGetValue(command.Id, out var contribution);
                    items.Add(Contribution(
                        manifest.Id,
                        ContributionPoints.Command,
                        command.Id,
                        contribution?.DisplayName,
                        command with { IsAvailable = available, DisplayName = contribution?.DisplayName }));
                    declared.Remove(command.Id);
                }

                foreach (var contribution in declared.Values)
                {
                    items.Add(Contribution(
                        manifest.Id,
                        ContributionPoints.Command,
                        contribution.Id,
                        contribution.DisplayName,
                        new PluginCommandDescriptor(
                            contribution.Id,
                            manifest.Id,
                            contribution.TextKey ?? contribution.Id,
                            null)
                        {
                            DisplayName = contribution.DisplayName,
                            IsAvailable = available,
                        }));
                }

                if (handle.State == PluginState.Active)
                {
                    foreach (var driver in _registry.Drivers.Where(item =>
                                 string.Equals(item.PluginId, manifest.Id, StringComparison.Ordinal)))
                    {
                        items.Add(Contribution(
                            manifest.Id,
                            ContributionPoints.Driver,
                            driver.Id,
                            driver.Name,
                            driver));
                    }
                }
            }

            try
            {
                _contributions.Replace(manifest.Id, items);
            }
            catch (ModuleException ex)
            {
                // 跨插件命令 ID 撞车：保留旧贡献并告警，不让一个坏插件拖垮其余插件。
                _logger?.LogWarning("插件 {PluginId} 的贡献注册被拒：{Message}", manifest.Id, ex.Message);
            }
        }
    }

    private static RegisteredContribution Contribution(
        string moduleId,
        string point,
        string id,
        string? displayName,
        object value) =>
        new(moduleId, new ModuleContribution(point, id, displayName), value);

    private void RaiseChanged()
    {
        SyncContributions();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>依赖排序结果；插件按 Order 加载，Errors 里的插件标记为 Faulted。</summary>
    private sealed record PluginDependencyPlan(
        IReadOnlyList<PluginHandle> Ordered,
        IReadOnlyDictionary<string, string> Errors);
}
