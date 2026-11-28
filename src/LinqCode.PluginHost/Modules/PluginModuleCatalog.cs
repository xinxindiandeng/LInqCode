using LinqCode.Abstractions.Modules;
using LinqCode.PluginHost.Discovery;

namespace LinqCode.PluginHost.Modules;

/// <summary>发现阶段被排除在模块表之外的插件；原因同时写进日志，不进模块表。</summary>
public sealed record PluginModuleSkip(string Id, string Reason);

/// <summary>
/// 插件目录 → 模块描述符。组合期调用一次：只扫目录、读 plugin.json，不加载程序集，
/// 因此不会拖慢冷启动（实测插件目录为空时开销可忽略）。
/// </summary>
public sealed record PluginModuleCatalog(
    IReadOnlyList<ModuleDescriptor> Descriptors,
    IReadOnlyList<PluginModuleSkip> Skipped)
{
    public static PluginModuleCatalog Empty { get; } = new(
        Array.Empty<ModuleDescriptor>(),
        Array.Empty<PluginModuleSkip>());

    /// <summary>
    /// 扫描 <see cref="PluginHostOptions.PluginRoots"/> 并映射为描述符。
    /// </summary>
    /// <param name="options">宿主配置：扫描根、签名信任锚、宿主/API 版本与是否启用。</param>
    /// <param name="reservedModuleIds">已占用的模块 ID（内置模块）；冲突的插件不进模块表。</param>
    public static PluginModuleCatalog Build(
        PluginHostOptions options,
        IEnumerable<string>? reservedModuleIds = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Enabled)
        {
            return Empty;
        }

        IReadOnlyList<PluginDiscoveryItem> items;
        try
        {
            items = PluginDiscovery.Discover(
                options.PluginRoots,
                PluginHostEnvironment.FromOptions(options),
                options.DiscoveryCache);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录不可读不该拦住主窗口：插件表为空，原因留给插件管理对话框。
            return new PluginModuleCatalog(
                Array.Empty<ModuleDescriptor>(),
                [new PluginModuleSkip("*", $"扫描插件目录失败：{ex.Message}")]);
        }

        var reserved = new HashSet<string>(reservedModuleIds ?? [], StringComparer.Ordinal);
        var disabled = new ModuleStateStore(options.StateRoot, PluginHost.PluginStateFileName);
        var descriptors = new List<ModuleDescriptor>(items.Count);
        var skipped = new List<PluginModuleSkip>();

        foreach (var item in items)
        {
            if (!item.IsValid || item.Manifest is null)
            {
                skipped.Add(new PluginModuleSkip(
                    item.Id ?? Path.GetFileName(item.Directory),
                    $"{item.ErrorCode}: {item.ErrorMessage}"));
                continue;
            }

            var manifest = item.Manifest;
            if (reserved.Contains(manifest.Id))
            {
                skipped.Add(new PluginModuleSkip(manifest.Id, "插件 ID 与内置模块冲突，未进入模块表"));
                continue;
            }

            if (disabled.IsDisabled(manifest.Id))
            {
                // 用户禁用是插件宿主的真相（plugin-state.json）；内核不该再给它一个"Registered"的假状态。
                skipped.Add(new PluginModuleSkip(manifest.Id, "插件已被用户禁用，未进入模块表"));
                continue;
            }

            if (manifest.Dependencies.Any(dependency =>
                    string.Equals(dependency.Id, manifest.Id, StringComparison.Ordinal)))
            {
                // 内核的 ModuleValidator 直接拒自依赖；在这里挡掉，避免整张模块表构造失败。
                skipped.Add(new PluginModuleSkip(manifest.Id, "插件声明依赖自身，模块内核不接受"));
                continue;
            }

            descriptors.Add(PluginModuleDescriptorFactory.Create(manifest, item.Directory));
        }

        return new PluginModuleCatalog(
            descriptors.OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal).ToArray(),
            skipped);
    }
}
