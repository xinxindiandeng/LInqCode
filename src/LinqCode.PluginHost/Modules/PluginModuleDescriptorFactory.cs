using LinqCode.Abstractions.Modules;

namespace LinqCode.PluginHost.Modules;

/// <summary>
/// 清单 → 内核模块描述符。只读清单、不加载程序集：发现阶段把插件挂进模块表，
/// 激活仍然是懒的（由清单的 <c>activation</c> 决定）。
/// </summary>
/// <remarks>
/// 插件不实现 <see cref="IModule"/>，由 <see cref="PluginModuleAdapter"/> 把
/// «激活/挂起» 映射到插件宿主；<c>LinqCode.Extensibility</c> 因此不需要引用内核。
/// </remarks>
public static class PluginModuleDescriptorFactory
{
    private static readonly Dictionary<string, string> ContributionPointsByManifestKind =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["commands"] = ContributionPoints.Command,
            ["dataContextDrivers"] = ContributionPoints.Driver,
            ["resultRenderers"] = ContributionPoints.Renderer,
            ["languages"] = ContributionPoints.Language,
        };

    public static ModuleDescriptor Create(PluginManifest manifest, string directory)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrEmpty(directory);

        return new ModuleDescriptor(
            manifest.Id,
            manifest.Name,
            manifest.Version,
            manifest.ApiVersion,
            ModuleKind.Plugin,
            ToUnloadPolicy(manifest.Unload),
            ToActivation(manifest.Activation),
            ToContributions(manifest),
            manifest.Dependencies
                .Select(dependency => new ModuleDependency(dependency.Id, dependency.VersionRange))
                .ToArray(),
            [manifest.Kind],
            Path.GetFullPath(directory));
    }

    /// <summary>manual/idle/never 一一对应；清单层已校验取值，未知值退回 manual。</summary>
    public static ModuleUnloadPolicy ToUnloadPolicy(string? unload) => unload?.ToLowerInvariant() switch
    {
        "idle" => ModuleUnloadPolicy.Idle,
        "never" => ModuleUnloadPolicy.Never,
        _ => ModuleUnloadPolicy.Manual,
    };

    /// <summary>
    /// 无法解析的激活事件直接跳过；一条都不剩时退回 <c>onDemand</c>，
    /// 避免插件因为“激活事件写错”被模块内核当成常驻模块在启动时拉起。
    /// </summary>
    public static IReadOnlyList<ActivationEvent> ToActivation(IReadOnlyList<string>? activation)
    {
        if (activation is null || activation.Count == 0)
        {
            return [ActivationEvent.OnDemand];
        }

        var events = new List<ActivationEvent>(activation.Count);
        foreach (var trigger in activation)
        {
            if (ActivationEvent.TryParse(trigger, out var parsed) && parsed is not null)
            {
                events.Add(parsed);
            }
        }

        return events.Count == 0 ? [ActivationEvent.OnDemand] : events;
    }

    public static IReadOnlyList<ModuleContribution> ToContributions(PluginManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (manifest.Contributions.Count == 0)
        {
            return Array.Empty<ModuleContribution>();
        }

        var contributions = new List<ModuleContribution>(manifest.Contributions.Count);
        foreach (var contribution in manifest.Contributions)
        {
            if (!ContributionPointsByManifestKind.TryGetValue(contribution.Kind, out var point))
            {
                // 清单层已经用 KnownContributionKinds 卡过；这里仅防御未来新增类型。
                continue;
            }

            contributions.Add(new ModuleContribution(point, contribution.Id, contribution.DisplayName));
        }

        return contributions;
    }
}
