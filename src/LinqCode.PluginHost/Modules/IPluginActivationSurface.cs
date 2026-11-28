using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost.Modules;

/// <summary>
/// 模块内核需要的插件激活面：按插件 ID 激活与挂起，**不改持久化状态**。
/// 禁用/卸载这类用户意图仍只由 <see cref="IPluginManager"/> 写，避免出现两套“插件被禁用”的真相。
/// </summary>
public interface IPluginActivationSurface
{
    /// <summary>
    /// 确保插件处于 Active；必要时按目录补一次发现。
    /// 失败返回 <see cref="PluginLoadResult.Success"/> 为 false 的结果，不抛异常。
    /// </summary>
    Task<PluginLoadResult> ActivateForModuleAsync(
        string pluginId,
        string? pluginDirectory,
        CancellationToken cancellationToken);

    /// <summary>
    /// 把插件退回 <see cref="PluginState.Registered"/>（可再次激活），
    /// 释放程序集加载上下文与进程插件子进程；与 <c>UnloadAsync</c> 的终态语义不同。
    /// </summary>
    Task SuspendForModuleAsync(string pluginId, CancellationToken cancellationToken);
}
