using System.Text.Json;
using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost;

// 结构化字段的反序列化：激活事件、贡献项、能力、权限、依赖。只转形状，判合法性交给 Validate。
public sealed partial record PluginManifest
{

    private static string[] ReadActivation(JsonElement root)
    {
        if (!root.TryGetProperty("activation", out var value))
        {
            return [.. DefaultActivation];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "activation 必须是字符串数组");
        }

        var triggers = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new PluginManifestException(PluginErrorCodes.ManifestField, "activation 必须是字符串数组");
            }

            triggers.Add(item.GetString()!);
        }

        return triggers.ToArray();
    }

    private static IReadOnlyList<PluginContribution> ReadContributions(JsonElement root)
    {
        if (!root.TryGetProperty("contributions", out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<PluginContribution>();
        }

        var contributions = new List<PluginContribution>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new PluginManifestException(PluginErrorCodes.ManifestField, "contributions 必须是对象数组");
            }

            var kind = OptionalString(item, "kind");
            var id = OptionalString(item, "id");
            if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(id))
            {
                throw new PluginManifestException(
                    PluginErrorCodes.ManifestField,
                    "贡献项必须包含 kind 与 id");
            }

            contributions.Add(new PluginContribution(
                kind,
                id,
                OptionalString(item, "textKey"),
                OptionalString(item, "name")));
        }

        return contributions;
    }

    private static int ReadManifestVersion(JsonElement root)
    {
        if (!root.TryGetProperty("manifestVersion", out var value))
        {
            return 1;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var version))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "manifestVersion 必须是整数");
        }

        return version;
    }

    private static PluginCapabilities ReadCapabilities(JsonElement root)
    {
        var capabilities = PluginCapabilities.None;
        foreach (var name in ReadStringArray(root, "capabilities"))
        {
            if (!KnownCapabilities.TryGetValue(name, out var capability))
            {
                throw new PluginManifestException(PluginErrorCodes.ManifestField, $"未知插件能力：{name}");
            }

            capabilities |= capability;
        }

        return capabilities;
    }

    private static PluginPermissions ReadPermissions(JsonElement root)
    {
        var permissions = PluginPermissions.None;
        foreach (var name in ReadStringArray(root, "permissions"))
        {
            if (!KnownPermissions.TryGetValue(name, out var permission))
            {
                throw new PluginManifestException(PluginErrorCodes.Permission, $"未知插件权限：{name}");
            }

            permissions |= permission;
        }

        return permissions;
    }

    private static IReadOnlyList<PluginDependency> ReadDependencies(JsonElement root)
    {
        if (!root.TryGetProperty("dependencies", out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<PluginDependency>();
        }

        var dependencies = new List<PluginDependency>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new PluginManifestException(PluginErrorCodes.Dependency, "dependencies 必须是对象数组");
            }

            var id = OptionalString(item, "id");
            var range = OptionalString(item, "version");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(range))
            {
                throw new PluginManifestException(PluginErrorCodes.Dependency, "依赖必须包含 id 与 version");
            }

            dependencies.Add(new PluginDependency(id, range));
        }

        return dependencies;
    }
}