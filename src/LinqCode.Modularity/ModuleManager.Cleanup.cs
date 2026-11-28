using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity;

public sealed partial class ModuleManager
{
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
}
