using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity;

public sealed partial class ModuleManager
{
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

    private static void AttachReportId(Exception exception, string? reportId)
    {
        if (!string.IsNullOrEmpty(reportId) &&
            !string.Equals(reportId, "--------", StringComparison.Ordinal))
        {
            exception.Data["ReportId"] = reportId;
        }
    }
}
