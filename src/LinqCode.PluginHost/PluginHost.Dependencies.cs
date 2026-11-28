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
    /// 插件依赖：版本范围在插件层校验（内核不知道插件版本语义），
    /// 拓扑排序与循环检测直接复用内核的 <see cref="ModuleGraph"/>，避免两份算法漂移。
    /// </summary>
    private static PluginDependencyPlan BuildDependencyPlan(IReadOnlyList<PluginHandle> handles)
    {
        var byId = handles.ToDictionary(handle => handle.Manifest.Id, StringComparer.Ordinal);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var descriptors = new List<ModuleDescriptor>(handles.Count);

        foreach (var handle in handles)
        {
            var manifest = handle.Manifest;
            var dependencies = new List<ModuleDependency>();

            foreach (var dependency in manifest.Dependencies)
            {
                if (!byId.TryGetValue(dependency.Id, out var target))
                {
                    errors[manifest.Id] = $"依赖插件缺失：{dependency.Id} {dependency.VersionRange}";
                    continue;
                }

                if (!PluginVersionRange.TryParse(dependency.VersionRange, out var range) ||
                    !range.IsSatisfiedBy(ParseVersion(target.Manifest.Version)))
                {
                    errors[manifest.Id] =
                        $"依赖版本不满足：{dependency.Id} 需要 {dependency.VersionRange}，实际 {target.Manifest.Version}";
                    continue;
                }

                dependencies.Add(new ModuleDependency(dependency.Id, dependency.VersionRange));
            }

            descriptors.Add(new ModuleDescriptor(
                manifest.Id,
                manifest.Name,
                manifest.Version,
                manifest.ApiVersion,
                ModuleKind.Plugin,
                ModuleUnloadPolicy.Manual,
                Array.Empty<ActivationEvent>(),
                Array.Empty<ModuleContribution>(),
                dependencies));
        }

        var graph = new ModuleGraph(descriptors).Build();
        foreach (var error in graph.Errors)
        {
            if (errors.ContainsKey(error.ModuleId))
            {
                continue;
            }

            // 内核报的是模块码（MOD003），插件对外仍用 PLG012 + 插件口径的措辞。
            errors[error.ModuleId] = error.Code == ModuleErrorCodes.DependencyCycle
                ? $"插件依赖存在循环：{error.ModuleId}"
                : error.Message;
        }

        // 版本范围失败的内核并不知道，需要自己把失败传给下游依赖者。
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var descriptor in descriptors)
            {
                if (errors.ContainsKey(descriptor.Id))
                {
                    continue;
                }

                var broken = descriptor.Dependencies.FirstOrDefault(dependency => errors.ContainsKey(dependency.Id));
                if (broken is null)
                {
                    continue;
                }

                errors[descriptor.Id] = $"依赖 {broken.Id} 无法加载：{errors[broken.Id]}";
                changed = true;
            }
        }

        return new PluginDependencyPlan(
            graph.Ordered
                .Where(id => !errors.ContainsKey(id))
                .Select(id => byId[id])
                .ToArray(),
            errors);
    }

    private static Version ParseVersion(string version) =>
        Version.TryParse(version, out var parsed) ? parsed : new Version(0, 0, 0);

    /// <summary>依赖排序结果；插件按 Order 加载，Errors 里的插件标记为 Faulted。</summary>
    private sealed record PluginDependencyPlan(
        IReadOnlyList<PluginHandle> Ordered,
        IReadOnlyDictionary<string, string> Errors);
}
