using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity;

public sealed partial class ModuleManager
{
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
}
