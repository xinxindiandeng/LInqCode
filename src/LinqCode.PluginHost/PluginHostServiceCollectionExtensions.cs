using LinqCode.Abstractions.Modules;
using LinqCode.PluginHost.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LinqCode.PluginHost;

/// <summary>插件宿主在组合根里的接线点。</summary>
public static class PluginHostServiceCollectionExtensions
{
    /// <summary>
    /// 注册插件模块加载器，并返回发现阶段得到的插件描述符。
    /// 返回的 <see cref="PluginModuleCatalog.Descriptors"/> 必须在构建容器前交给
    /// <c>AddLpModules</c>：内核的模块表是构造期快照，晚注册的描述符不会进表。
    /// </summary>
    /// <param name="services">容器。</param>
    /// <param name="options">宿主配置；这里只用其扫描根/签名/版本等纯配置字段。</param>
    /// <param name="reservedModuleIds">已占用的模块 ID（内置模块），冲突的插件不进模块表。</param>
    public static PluginModuleCatalog AddPluginModuleLoading(
        this IServiceCollection services,
        PluginHostOptions options,
        IEnumerable<string>? reservedModuleIds = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        var catalog = PluginModuleCatalog.Build(options, reservedModuleIds);
        services.TryAddSingleton<IPluginActivationSurface>(sp => sp.GetRequiredService<PluginHost>());
        services.AddSingleton<IModuleLoader>(sp =>
            new PluginModuleLoader(sp.GetRequiredService<IPluginActivationSurface>()));
        return catalog;
    }
}
