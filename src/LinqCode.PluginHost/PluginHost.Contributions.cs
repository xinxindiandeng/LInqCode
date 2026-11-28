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
    /// 把当前所有插件的命令/驱动贡献刷进贡献表。状态一变就整体重建单插件的贡献，
    /// 因此消费方永远看不到“先删后加”的空窗。
    /// </summary>
    private void SyncContributions()
    {
        PluginHandle[] handles;
        lock (_gate)
        {
            handles = _handles.Values.ToArray();
        }

        foreach (var handle in handles)
        {
            var manifest = handle.Manifest;
            var items = new List<RegisteredContribution>();

            if (handle.State is not (PluginState.Unloaded or PluginState.Rejected))
            {
                var available = handle.State is PluginState.Active or PluginState.Registered;
                var declared = manifest.CommandContributions
                    .ToDictionary(contribution => contribution.Id, StringComparer.Ordinal);

                // 激活后运行时命令更准（带默认手势），优先用它。
                foreach (var command in _registry.Commands.Where(item =>
                             string.Equals(item.PluginId, manifest.Id, StringComparison.Ordinal)))
                {
                    declared.TryGetValue(command.Id, out var contribution);
                    items.Add(Contribution(
                        manifest.Id,
                        ContributionPoints.Command,
                        command.Id,
                        contribution?.DisplayName,
                        command with { IsAvailable = available, DisplayName = contribution?.DisplayName }));
                    declared.Remove(command.Id);
                }

                foreach (var contribution in declared.Values)
                {
                    items.Add(Contribution(
                        manifest.Id,
                        ContributionPoints.Command,
                        contribution.Id,
                        contribution.DisplayName,
                        new PluginCommandDescriptor(
                            contribution.Id,
                            manifest.Id,
                            contribution.TextKey ?? contribution.Id,
                            null)
                        {
                            DisplayName = contribution.DisplayName,
                            IsAvailable = available,
                        }));
                }

                if (handle.State == PluginState.Active)
                {
                    foreach (var driver in _registry.Drivers.Where(item =>
                                 string.Equals(item.PluginId, manifest.Id, StringComparison.Ordinal)))
                    {
                        items.Add(Contribution(
                            manifest.Id,
                            ContributionPoints.Driver,
                            driver.Id,
                            driver.Name,
                            driver));
                    }
                }
            }

            try
            {
                _contributions.Replace(manifest.Id, items);
            }
            catch (ModuleException ex)
            {
                // 跨插件命令 ID 撞车：保留旧贡献并告警，不让一个坏插件拖垮其余插件。
                _logger?.LogWarning("插件 {PluginId} 的贡献注册被拒：{Message}", manifest.Id, ex.Message);
            }
        }
    }

    private static RegisteredContribution Contribution(
        string moduleId,
        string point,
        string id,
        string? displayName,
        object value) =>
        new(moduleId, new ModuleContribution(point, id, displayName), value);

    private void RaiseChanged()
    {
        SyncContributions();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
