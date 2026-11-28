using LinqCode.Abstractions.Modules;
using LinqCode.Modularity.Loaders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.Modularity;

public static class ModuleServiceCollectionExtensions
{
    /// <summary>
    /// 注册模块内核；内置模块的 ConfigureServices 会在容器构建前执行。
    /// </summary>
    /// <param name="services">容器。</param>
    /// <param name="registrations">内置模块；每个自带工厂。</param>
    /// <param name="options">内核选项。</param>
    /// <param name="additionalDescriptors">
    /// 只有描述符、没有工厂的模块（当前是插件：由各自的 <c>IModuleLoader</c> 负责加载）。
    /// 必须在容器构建前传入——模块管理器在构造时就把模块表拍成快照。
    /// </param>
    public static IServiceCollection AddLpModules(
        this IServiceCollection services,
        IReadOnlyList<ModuleRegistration> registrations,
        ModuleOptions options,
        IEnumerable<ModuleDescriptor>? additionalDescriptors = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(registrations);
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.StateRoot))
        {
            throw new ArgumentException("ModuleOptions.StateRoot 不能为空", nameof(options));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var registration in registrations)
        {
            ArgumentNullException.ThrowIfNull(registration);
            if (!ids.Add(registration.Descriptor.Id))
            {
                throw new ModuleException(
                    ModuleErrorCodes.InvalidDescriptor,
                    $"模块 id 重复：{registration.Descriptor.Id}");
            }

            registration.ConfigureServices?.Invoke(services);
        }

        var descriptors = registrations.Select(item => item.Descriptor).ToList();
        foreach (var descriptor in additionalDescriptors ?? [])
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            // 内置模块优先；调用方（插件目录）已经把自己那边冲突的项挑掉了，这里只防重。
            if (ids.Add(descriptor.Id))
            {
                descriptors.Add(descriptor);
            }
        }

        services.TryAddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(options);
        services.AddSingleton<IReadOnlyList<ModuleRegistration>>(registrations);
        services.AddSingleton(_ => new ModuleRegistry(descriptors));
        services.AddSingleton(sp => new ModuleGraph(sp.GetRequiredService<ModuleRegistry>().All));
        services.AddSingleton(_ => new ModuleStateStore(options.StateRoot, options.StateFileName));
        services.AddSingleton(sp =>
        {
            var moduleOptions = sp.GetRequiredService<ModuleOptions>();
            return new ModuleHealth(moduleOptions.FailureWindow, moduleOptions.FailureThreshold);
        });
        services.AddSingleton<IModuleHealth>(sp => sp.GetRequiredService<ModuleHealth>());
        services.AddSingleton<ContributionRegistry>();
        services.AddSingleton<IContributionRegistry>(sp => sp.GetRequiredService<ContributionRegistry>());
        services.AddSingleton<LeaseManager>();
        services.AddSingleton<ActivationScheduler>();
        services.AddSingleton<IModuleLoader, BuiltinModuleLoader>();
        services.AddSingleton<ModuleManager>();
        services.AddSingleton<IModuleManager>(sp => sp.GetRequiredService<ModuleManager>());
        services.AddSingleton<IModuleRuntime>(sp => sp.GetRequiredService<ModuleManager>());

        return services;
    }
}
