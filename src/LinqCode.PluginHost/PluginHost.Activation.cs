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

public sealed partial class PluginHost
{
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

    /// <summary>按清单形态分派到进程内加载器或进程加载器。</summary>
    private Task<PluginLoadResult> LoadHandleAsync(PluginHandle handle, CancellationToken cancellationToken) =>
        handle.Manifest.IsProcess
            ? _processLoader.LoadAsync(handle, cancellationToken)
            : _loader.LoadAsync(handle, cancellationToken);
}
