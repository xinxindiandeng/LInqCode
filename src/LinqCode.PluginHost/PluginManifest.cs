using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost;

/// <summary>plugin.json 的解析与静态校验；不执行插件代码。</summary>
public sealed partial record PluginManifest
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

    public bool IsApiCompatible(Version hostApiVersion) =>
        System.Version.TryParse(ApiVersion, out var api) && api.Major == hostApiVersion.Major;

    public bool IsHostCompatible(Version hostVersion) =>
        PluginVersionRange.TryParse(RequiresHost, out var range) && range.IsSatisfiedBy(hostVersion);
}
