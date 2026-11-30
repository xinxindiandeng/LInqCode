using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost;

// 贡献点与激活事件的联合校验：激活目标必须是已声明的命令贡献，所以两件事同片。
public sealed partial record PluginManifest
{

    private void ValidateContributions()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var contribution in Contributions)
        {
            if (string.IsNullOrWhiteSpace(contribution.Id))
            {
                throw new PluginManifestException(PluginErrorCodes.ManifestField, "贡献项缺少 id");
            }

            if (!seen.Add(contribution.Id))
            {
                throw new PluginManifestException(
                    PluginErrorCodes.ManifestField,
                    $"贡献 ID 重复：{contribution.Id}");
            }

            if (RejectedContributionKinds.Contains(contribution.Kind))
            {
                throw new PluginManifestException(
                    PluginErrorCodes.ManifestField,
                    $"插件不允许贡献 UI/面板：{contribution.Kind}");
            }

            if (!KnownContributionKinds.TryGetValue(contribution.Kind, out var capability))
            {
                throw new PluginManifestException(
                    PluginErrorCodes.ManifestField,
                    $"未知贡献类型：{contribution.Kind}");
            }

            if ((Capabilities & capability) != capability)
            {
                throw new PluginManifestException(
                    PluginErrorCodes.Capability,
                    $"贡献 {contribution.Id} 需要能力 {contribution.Kind}，但清单未声明");
            }

            if (string.Equals(contribution.Kind, CommandsContribution, StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(contribution.TextKey))
            {
                throw new PluginManifestException(
                    PluginErrorCodes.ManifestField,
                    $"命令贡献缺少 textKey：{contribution.Id}");
            }
        }

        if ((Capabilities & PluginCapabilities.Commands) == PluginCapabilities.Commands &&
            Contributions.All(contribution =>
                !string.Equals(contribution.Kind, CommandsContribution, StringComparison.OrdinalIgnoreCase)))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                "v2 命令插件必须声明 commands 贡献，宿主据此在加载前展示菜单");
        }
    }

    private void ValidateActivation()
    {
        if (Activation.Count == 0)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "activation 至少声明 1 项");
        }

        foreach (var trigger in Activation)
        {
            if (string.Equals(trigger, "onStartup", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trigger, "onDemand", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            const string commandPrefix = "onCommand:";
            if (trigger.StartsWith(commandPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var commandId = trigger[commandPrefix.Length..];
                if (!DeclaresCommand(commandId))
                {
                    throw new PluginManifestException(
                        PluginErrorCodes.ManifestField,
                        $"激活目标不存在：{trigger}");
                }

                continue;
            }

            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"未知激活事件：{trigger}");
        }
    }
}