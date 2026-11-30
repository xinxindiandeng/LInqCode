using System.Text.Json;

namespace LinqCode.PluginHost;

// 入口与标量原语：读文件、解析 JSON、取必填/可选字符串。校验不在这里做。
public sealed partial record PluginManifest
{

    public static PluginManifest Load(string pluginDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginDirectory);
        var path = Path.Combine(pluginDirectory, "plugin.json");
        if (!File.Exists(path))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestInvalid, $"插件目录缺少 plugin.json：{pluginDirectory}");
        }

        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestInvalid, $"plugin.json 不是合法 JSON：{path}", ex);
        }
        catch (IOException ex)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestInvalid, $"无法读取 plugin.json：{path}", ex);
        }
    }

    public static PluginManifest Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestInvalid, "plugin.json 不是合法 JSON。", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new PluginManifestException(PluginErrorCodes.ManifestInvalid, "plugin.json 根节点必须是对象");
            }

            var requires = root.TryGetProperty("requires", out var requiresElement) &&
                           requiresElement.ValueKind == JsonValueKind.Object
                ? requiresElement
                : default;

            var manifest = new PluginManifest
            {
                Id = RequireString(root, "id"),
                Name = RequireString(root, "name"),
                Version = RequireString(root, "version"),
                ApiVersion = RequireString(root, "apiVersion"),
                EntryAssembly = OptionalString(root, "entryAssembly") ?? string.Empty,
                EntryType = OptionalString(root, "entryType") ?? string.Empty,
                EntryExecutable = OptionalString(root, "entryExecutable") ?? string.Empty,
                ManifestVersion = ReadManifestVersion(root),
                Kind = OptionalString(root, "kind") ?? AssemblyKind,
                Unload = OptionalString(root, "unload") ?? "manual",
                Activation = ReadActivation(root),
                Contributions = ReadContributions(root),
                RequiresHost = requires.ValueKind == JsonValueKind.Object
                    ? OptionalString(requires, "host") ?? string.Empty
                    : string.Empty,
                RequiresRuntime = requires.ValueKind == JsonValueKind.Object
                    ? OptionalString(requires, "runtime") ?? string.Empty
                    : string.Empty,
                Capabilities = ReadCapabilities(root),
                Permissions = ReadPermissions(root),
                Dependencies = ReadDependencies(root),
                Publisher = OptionalString(root, "publisher"),
                Description = OptionalString(root, "description"),
                Signature = OptionalString(root, "signature"),
            };

            manifest.Validate();
            return manifest;
        }
    }

    private static string RequireString(JsonElement root, string name)
    {
        var value = OptionalString(root, name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"plugin.json 缺少必填字段 {name}");
        }

        return value;
    }

    private static string? OptionalString(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static IReadOnlyList<string> ReadStringArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString()!)
            .ToArray();
    }
}