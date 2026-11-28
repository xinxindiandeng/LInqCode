using System.Text.Json;
using System.Text.RegularExpressions;
using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost;

public sealed class PluginManifestException : Exception
{
    public PluginManifestException(string message)
        : this(PluginErrorCodes.ManifestField, message)
    {
    }

    public PluginManifestException(string message, Exception innerException)
        : this(PluginErrorCodes.ManifestField, message, innerException)
    {
    }

    public PluginManifestException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public PluginManifestException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}

public sealed record PluginDependency(string Id, string VersionRange);

/// <summary>清单声明的贡献点；kind 必须与插件能力匹配，命令贡献携带本地化键。</summary>
public sealed record PluginContribution(
    string Kind,
    string Id,
    string? TextKey = null,
    string? DisplayName = null);

/// <summary>plugin.json 的解析与静态校验；不执行插件代码。</summary>
public sealed record PluginManifest
{
    public const int CurrentManifestVersion = 2;

    public const string CommandsContribution = "commands";

    public const string AssemblyKind = "assembly";

    public const string ProcessKind = "process";

    private static readonly Dictionary<string, PluginCapabilities> KnownCapabilities =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["dataContextDriver"] = PluginCapabilities.DataContextDriver,
            ["resultRenderer"] = PluginCapabilities.ResultRenderer,
            ["commands"] = PluginCapabilities.Commands,
            ["language"] = PluginCapabilities.Language,
        };

    private static readonly Dictionary<string, PluginCapabilities> KnownContributionKinds =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["commands"] = PluginCapabilities.Commands,
            ["dataContextDrivers"] = PluginCapabilities.DataContextDriver,
            ["resultRenderers"] = PluginCapabilities.ResultRenderer,
            ["languages"] = PluginCapabilities.Language,
        };

    private static readonly HashSet<string> RejectedContributionKinds =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "panel", "panels", "ui", "xaml", "toolWindow", "toolWindows",
        };

    private static readonly string[] DefaultActivation = ["onStartup"];

    private static readonly HashSet<string> KnownUnloadPolicies =
        new(StringComparer.OrdinalIgnoreCase) { "manual", "idle", "never" };

    private static readonly Dictionary<string, PluginPermissions> KnownPermissions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["fileRead"] = PluginPermissions.FileRead,
            ["fileWrite"] = PluginPermissions.FileWrite,
            ["network"] = PluginPermissions.Network,
            ["process"] = PluginPermissions.Process,
            ["clipboard"] = PluginPermissions.Clipboard,
        };

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Version { get; init; }

    public required string ApiVersion { get; init; }

    /// <summary>assembly 插件的入口程序集；process 插件留空。</summary>
    public string EntryAssembly { get; init; } = string.Empty;

    /// <summary>assembly 插件的入口类型全名；process 插件留空。</summary>
    public string EntryType { get; init; } = string.Empty;

    /// <summary>process 插件的入口可执行文件（插件目录内相对路径）；assembly 插件留空。</summary>
    public string EntryExecutable { get; init; } = string.Empty;

    /// <summary>清单版本；缺省按 v1 解释，v1 仍全量激活。</summary>
    public int ManifestVersion { get; init; } = 1;

    /// <summary>插件形态：assembly（进程内 ALC 加载）或 process（独立进程 + 命名管道）。</summary>
    public string Kind { get; init; } = AssemblyKind;

    /// <summary>卸载策略（manual/idle/never）；P3 仅解析校验，P4 才执行。</summary>
    public string Unload { get; init; } = "manual";

    /// <summary>激活事件：onStartup、onDemand、onCommand:&lt;id&gt;。</summary>
    public IReadOnlyList<string> Activation { get; init; } = ["onStartup"];

    public IReadOnlyList<PluginContribution> Contributions { get; init; } = Array.Empty<PluginContribution>();

    public PluginCapabilities Capabilities { get; init; }

    public PluginPermissions Permissions { get; init; }

    public required string RequiresHost { get; init; }

    public string RequiresRuntime { get; init; } = "net10.0";

    public IReadOnlyList<PluginDependency> Dependencies { get; init; } = Array.Empty<PluginDependency>();

    public string? Publisher { get; init; }

    public string? Description { get; init; }

    public string? Signature { get; init; }

    /// <summary>v2 未声明 onStartup 时可延迟到首次使用时激活。</summary>
    public bool IsLazy =>
        ManifestVersion >= 2 &&
        !Activation.Any(trigger => string.Equals(trigger, "onStartup", StringComparison.OrdinalIgnoreCase));

    public bool IsProcess => string.Equals(Kind, ProcessKind, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<PluginContribution> CommandContributions =>
        Contributions
            .Where(contribution => string.Equals(contribution.Kind, CommandsContribution, StringComparison.OrdinalIgnoreCase))
            .ToArray();

    public bool DeclaresCommand(string commandId) =>
        CommandContributions.Any(contribution => string.Equals(contribution.Id, commandId, StringComparison.Ordinal));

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

    public void Validate()
    {
        if (Id.Length > 100 || !Regex.IsMatch(Id, @"^[a-z0-9]+(\.[a-z0-9\-]+)+$", RegexOptions.CultureInvariant))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"插件 id 必须是反向域名且不超过 100 字符：{Id}");
        }

        ValidateLength(Name, 100, "name");
        ValidateLength(Publisher, 100, "publisher");
        ValidateLength(Description, 500, "description");

        if (ManifestVersion is < 1 or > CurrentManifestVersion)
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"不支持的 manifestVersion：{ManifestVersion}（宿主支持 1..{CurrentManifestVersion}）");
        }

        if (!string.Equals(Kind, AssemblyKind, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Kind, ProcessKind, StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"kind 只能是 {AssemblyKind}/{ProcessKind}：{Kind}");
        }

        if (!KnownUnloadPolicies.Contains(Unload))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"unload 只能是 manual/idle/never：{Unload}");
        }

        if (ManifestVersion == 1 && Contributions.Count > 0)
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                "v1 清单不支持 contributions，请在宿主升级后改为 manifestVersion 2");
        }

        if (ManifestVersion == 2)
        {
            ValidateContributions();
            ValidateActivation();
        }

        if (!Regex.IsMatch(Version, @"^\d+\.\d+\.\d+([\-+].+)?$", RegexOptions.CultureInvariant))
        {
            throw new PluginManifestException(PluginErrorCodes.VersionRange, $"插件 version 必须符合 SemVer：{Version}");
        }

        if (!System.Version.TryParse(ApiVersion, out _))
        {
            throw new PluginManifestException(PluginErrorCodes.VersionRange, $"apiVersion 非法：{ApiVersion}");
        }

        if (string.IsNullOrWhiteSpace(RequiresHost) || !PluginVersionRange.TryParse(RequiresHost, out _))
        {
            throw new PluginManifestException(PluginErrorCodes.HostVersion, $"requires.host 缺失或非法：{RequiresHost}");
        }

        if (string.IsNullOrWhiteSpace(RequiresRuntime))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "plugin.json 缺少 requires.runtime");
        }

        if (Capabilities == PluginCapabilities.None)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "capabilities 至少声明 1 项");
        }

        if (IsProcess)
        {
            ValidateProcessEntry();
        }
        else
        {
            ValidateAssemblyEntry();
        }

        foreach (var dependency in Dependencies)
        {
            if (string.IsNullOrWhiteSpace(dependency.Id) || !PluginVersionRange.TryParse(dependency.VersionRange, out _))
            {
                throw new PluginManifestException(
                    PluginErrorCodes.Dependency,
                    $"依赖声明非法：{dependency.Id} {dependency.VersionRange}");
            }
        }
    }

    public bool IsApiCompatible(Version hostApiVersion) =>
        System.Version.TryParse(ApiVersion, out var api) && api.Major == hostApiVersion.Major;

    public bool IsHostCompatible(Version hostVersion) =>
        PluginVersionRange.TryParse(RequiresHost, out var range) && range.IsSatisfiedBy(hostVersion);

    public string ResolveEntryPath(string pluginDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginDirectory);
        var root = Path.GetFullPath(pluginDirectory);
        var entry = Path.GetFullPath(Path.Combine(root, EntryAssembly));
        var relative = Path.GetRelativePath(root, entry);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            throw new PluginManifestException(PluginErrorCodes.PathEscape, $"入口程序集逃逸插件目录：{EntryAssembly}");
        }

        return entry;
    }

    /// <summary>解析 process 插件的入口可执行文件；与程序集入口同样做目录逃逸校验。</summary>
    public string ResolveExecutablePath(string pluginDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginDirectory);
        if (string.IsNullOrWhiteSpace(EntryExecutable))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                "process 插件缺少 entryExecutable");
        }

        var root = Path.GetFullPath(pluginDirectory);
        var entry = Path.GetFullPath(Path.Combine(root, EntryExecutable));
        var relative = Path.GetRelativePath(root, entry);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            throw new PluginManifestException(
                PluginErrorCodes.PathEscape,
                $"入口可执行文件逃逸插件目录：{EntryExecutable}");
        }

        return entry;
    }

    private void ValidateAssemblyEntry()
    {
        if (string.IsNullOrWhiteSpace(EntryAssembly))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "plugin.json 缺少必填字段 entryAssembly");
        }

        if (!EntryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"entryAssembly 必须是 dll：{EntryAssembly}");
        }

        if (Path.IsPathRooted(EntryAssembly) ||
            EntryAssembly.Contains("..", StringComparison.Ordinal) ||
            EntryAssembly.Contains(':', StringComparison.Ordinal))
        {
            throw new PluginManifestException(PluginErrorCodes.PathEscape, $"entryAssembly 必须是插件目录内的相对路径：{EntryAssembly}");
        }

        if (string.IsNullOrWhiteSpace(EntryType) || !EntryType.Contains('.', StringComparison.Ordinal))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"entryType 必须是类型全名：{EntryType}");
        }
    }

    /// <summary>
    /// 进程插件的最小契约：v2 清单、只贡献命令、必须申明 process 权限。
    /// 驱动/渲染器/语言需要把宿主对象跨进程序列化，v1 明确不支持。
    /// </summary>
    private void ValidateProcessEntry()
    {
        if (ManifestVersion < CurrentManifestVersion)
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"process 插件要求 manifestVersion {CurrentManifestVersion}：{Id}");
        }

        if (!string.IsNullOrWhiteSpace(EntryAssembly) || !string.IsNullOrWhiteSpace(EntryType))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                "process 插件不应声明 entryAssembly/entryType，请改用 entryExecutable");
        }

        if (string.IsNullOrWhiteSpace(EntryExecutable))
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, "process 插件缺少 entryExecutable");
        }

        if (EntryExecutable.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new PluginManifestException(
                PluginErrorCodes.ManifestField,
                $"entryExecutable 不能是 dll：{EntryExecutable}");
        }

        if (Path.IsPathRooted(EntryExecutable) ||
            EntryExecutable.Contains("..", StringComparison.Ordinal) ||
            EntryExecutable.Contains(':', StringComparison.Ordinal))
        {
            throw new PluginManifestException(
                PluginErrorCodes.PathEscape,
                $"entryExecutable 必须是插件目录内的相对路径：{EntryExecutable}");
        }

        const PluginCapabilities processSupported = PluginCapabilities.Commands;
        if ((Capabilities & ~processSupported) != PluginCapabilities.None)
        {
            throw new PluginManifestException(
                PluginErrorCodes.Capability,
                $"process 插件 v1 只支持 commands 能力：{Capabilities}");
        }

        if ((Permissions & PluginPermissions.Process) != PluginPermissions.Process)
        {
            throw new PluginManifestException(
                PluginErrorCodes.Permission,
                "process 插件必须在 permissions 中声明 process");
        }
    }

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

    private static void ValidateLength(string? value, int max, string field)
    {
        if (value is not null && value.Length > max)
        {
            throw new PluginManifestException(PluginErrorCodes.ManifestField, $"{field} 超过 {max} 字符");
        }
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
