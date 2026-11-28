using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity;

public sealed partial class ModuleManager
{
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
}
