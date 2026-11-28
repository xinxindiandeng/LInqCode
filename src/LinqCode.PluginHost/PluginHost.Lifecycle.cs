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
}
