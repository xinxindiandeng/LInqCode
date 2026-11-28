using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity;

public sealed partial class ModuleManager
{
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
            // 诊断/排障时把 LINQCODE_MODULES_RUNTIME=legacy，不必回滚二进制。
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
}
