using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity;

public sealed partial class ModuleManager
{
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
}
