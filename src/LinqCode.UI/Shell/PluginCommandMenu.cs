using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Localization;

namespace LinqCode.UI.Shell;

/// <summary>插件菜单里的一行：显示名已解析、可用性已判定。</summary>
internal sealed record PluginCommandEntry(string CommandId, string Display, bool IsAvailable);

/// <summary>
/// 把贡献表里的命令贡献投影成菜单行。
/// 抽成纯函数是为了能离线断言「本地化键缺失时回退到清单 displayName」这类规则，
/// 不必真去渲染一个窗口。
/// </summary>
internal static class PluginCommandMenu
{
    public static IReadOnlyList<PluginCommandEntry> Build(
        IEnumerable<RegisteredContribution> contributions,
        ILocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        ArgumentNullException.ThrowIfNull(localizer);

        return contributions
            .Select(item => item.Value)
            .OfType<PluginCommandDescriptor>()
            .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
            .Select(descriptor => new PluginCommandEntry(
                descriptor.Id,
                ResolveDisplay(descriptor, localizer),
                descriptor.IsAvailable))
            .ToArray();
    }

    /// <summary>本地化键解析不到（返回键名本身）时依次回退到清单 displayName、键名。</summary>
    public static string ResolveDisplay(PluginCommandDescriptor descriptor, ILocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(localizer);

        var key = descriptor.TextKey;
        if (!string.IsNullOrWhiteSpace(key))
        {
            var text = localizer[key];
            if (!string.IsNullOrWhiteSpace(text) && !string.Equals(text, key, StringComparison.Ordinal))
            {
                return text;
            }
        }

        return string.IsNullOrWhiteSpace(descriptor.DisplayName) ? key : descriptor.DisplayName;
    }
}
