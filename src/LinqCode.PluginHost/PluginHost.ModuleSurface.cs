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
}
