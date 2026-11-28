using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost.Discovery;

/// <summary>宿主版本与运行时标识，用于插件清单兼容性校验。</summary>
public sealed record PluginHostEnvironment(
    Version HostVersion,
    Version HostApiVersion,
    string RuntimeMoniker,
    string? SignaturePublicKey = null,
    bool RequireSignature = false)
{
    public static PluginHostEnvironment Default { get; } = new(
        new Version(1, 0, 0),
        new Version(1, 0),
        "net10.0");

    /// <summary>从宿主配置派生环境：发现阶段与运行期必须用同一套版本/签名口径。</summary>
    public static PluginHostEnvironment FromOptions(PluginHostOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new PluginHostEnvironment(
            options.HostVersion,
            options.HostApiVersion,
            options.RuntimeMoniker,
            options.SignaturePublicKey,
            options.RequireSignature);
    }
}

/// <summary>发现结果条目；无效插件保留目录与错误码，供 UI 展示原因。</summary>
public sealed record PluginDiscoveryItem(
    string Directory,
    string? Id,
    PluginManifest? Manifest,
    string? ErrorCode,
    string? ErrorMessage)
{
    public bool IsValid => Manifest is not null && ErrorCode is null;
}

/// <summary>
/// 插件发现：扫描根目录下一层插件文件夹，读清单并做静态校验。
/// 不执行插件代码；重复 ID 按根目录优先级保留首个。
/// </summary>
public static class PluginDiscovery
{
    public const int MaxPlugins = 200;
    public const long MaxPluginBytes = 500L * 1024 * 1024;

    private static readonly HashSet<string> IgnoredDirectories =
        new(StringComparer.OrdinalIgnoreCase) { "bin", "obj", "node_modules" };

    public static IReadOnlyList<PluginDiscoveryItem> Discover(
        IReadOnlyList<string> roots,
        PluginHostEnvironment environment,
        PluginDiscoveryCache? cache = null)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(environment);

        var items = new List<PluginDiscoveryItem>();
        var seenIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var seenCommands = new Dictionary<string, string>(StringComparer.Ordinal);
        var count = 0;

        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            foreach (var directory in EnumeratePluginDirectories(root))
            {
                if (++count > MaxPlugins)
                {
                    items.Add(new PluginDiscoveryItem(
                        directory,
                        null,
                        null,
                        PluginErrorCodes.ManifestField,
                        $"插件数量超过上限 {MaxPlugins}"));
                    return items;
                }

                var item = cache is null
                    ? Inspect(directory, environment)
                    : cache.Inspect(directory, environment);
                if (item.IsValid && item.Manifest is { } manifest)
                {
                    if (seenIds.TryGetValue(manifest.Id, out var keptDirectory))
                    {
                        items.Add(new PluginDiscoveryItem(
                            directory,
                            manifest.Id,
                            manifest,
                            PluginErrorCodes.DuplicateId,
                            $"插件 ID {manifest.Id} 与 {keptDirectory} 冲突，已保留优先级更高者"));
                        continue;
                    }

                    var conflictingCommand = manifest.CommandContributions
                        .FirstOrDefault(contribution => seenCommands.ContainsKey(contribution.Id));
                    if (conflictingCommand is not null)
                    {
                        items.Add(new PluginDiscoveryItem(
                            directory,
                            manifest.Id,
                            manifest,
                            PluginErrorCodes.DuplicateId,
                            $"命令 ID {conflictingCommand.Id} 已被 {seenCommands[conflictingCommand.Id]} 声明"));
                        continue;
                    }

                    seenIds[manifest.Id] = directory;
                    foreach (var contribution in manifest.CommandContributions)
                    {
                        seenCommands[contribution.Id] = manifest.Id;
                    }
                }

                items.Add(item);
            }
        }

        return items
            .OrderBy(item => item.Id ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(item => item.IsValid ? 0 : 1)
            .ToArray();
    }

    private static IEnumerable<string> EnumeratePluginDirectories(string root)
    {
        foreach (var directory in Directory.EnumerateDirectories(root)
                     .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(directory);
            if (name.StartsWith('.') || IgnoredDirectories.Contains(name))
            {
                continue;
            }

            if (File.Exists(Path.Combine(directory, "plugin.json")))
            {
                yield return directory;
            }
        }
    }

    /// <summary>检查单个插件目录；供手动加载与测试使用。</summary>
    public static PluginDiscoveryItem Inspect(string directory, PluginHostEnvironment environment) =>
        InspectCore(directory, environment);

    internal static PluginDiscoveryItem InspectCore(string directory, PluginHostEnvironment environment)
    {
        PluginManifest manifest;
        try
        {
            manifest = PluginManifest.Load(directory);
        }
        catch (PluginManifestException ex)
        {
            return new PluginDiscoveryItem(directory, null, null, ex.Code, ex.Message);
        }

        if (!manifest.IsApiCompatible(environment.HostApiVersion))
        {
            return Reject(
                directory,
                manifest,
                PluginErrorCodes.ApiVersion,
                $"插件 API 版本 {manifest.ApiVersion} 与宿主 {environment.HostApiVersion} 主版本不兼容");
        }

        if (ValidateSignature(directory, manifest, environment) is { } signatureError)
        {
            return Reject(directory, manifest, PluginErrorCodes.Signature, signatureError);
        }

        if (!manifest.IsHostCompatible(environment.HostVersion))
        {
            return Reject(
                directory,
                manifest,
                PluginErrorCodes.HostVersion,
                $"宿主版本 {environment.HostVersion} 不满足插件要求 {manifest.RequiresHost}");
        }

        if (!string.Equals(manifest.RequiresRuntime, environment.RuntimeMoniker, StringComparison.OrdinalIgnoreCase))
        {
            return Reject(
                directory,
                manifest,
                PluginErrorCodes.HostVersion,
                $"插件要求运行时 {manifest.RequiresRuntime}，宿主为 {environment.RuntimeMoniker}");
        }

        string entryPath;
        try
        {
            entryPath = manifest.IsProcess
                ? manifest.ResolveExecutablePath(directory)
                : manifest.ResolveEntryPath(directory);
        }
        catch (PluginManifestException ex)
        {
            return Reject(directory, manifest, ex.Code, ex.Message);
        }

        if (!File.Exists(entryPath))
        {
            return Reject(
                directory,
                manifest,
                PluginErrorCodes.EntryMissing,
                manifest.IsProcess
                    ? $"入口可执行文件不存在：{manifest.EntryExecutable}"
                    : $"入口程序集不存在：{manifest.EntryAssembly}");
        }

        if (DirectorySize(directory) > MaxPluginBytes)
        {
            return Reject(
                directory,
                manifest,
                PluginErrorCodes.ManifestField,
                $"插件目录超过 {MaxPluginBytes / (1024 * 1024)} MB");
        }

        return new PluginDiscoveryItem(directory, manifest.Id, manifest, null, null);
    }

    private static string? ValidateSignature(
        string directory,
        PluginManifest manifest,
        PluginHostEnvironment environment)
    {
        if (manifest.Signature is null)
        {
            return environment.RequireSignature ? "清单缺少 signature，当前宿主强制要求签名。" : null;
        }

        if (string.IsNullOrWhiteSpace(environment.SignaturePublicKey))
        {
            // 没有信任锚就无法验签；放行等于把“有签名字段”当成“已验证”。
            return "清单包含 signature，但宿主未配置信任公钥，无法验证。";
        }

        string json;
        try
        {
            json = File.ReadAllText(Path.Combine(directory, "plugin.json"));
        }
        catch (IOException ex)
        {
            return $"读取清单失败，无法验证签名：{ex.Message}";
        }

        return PluginSignature.Verify(json, manifest.Signature, environment.SignaturePublicKey);
    }

    private static PluginDiscoveryItem Reject(
        string directory,
        PluginManifest manifest,
        string code,
        string message) =>
        new(directory, manifest.Id, manifest, code, message);

    private static long DirectorySize(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Select(path =>
                {
                    try
                    {
                        return new FileInfo(path).Length;
                    }
                    catch (IOException)
                    {
                        return 0L;
                    }
                })
                .Sum();
        }
        catch (IOException)
        {
            return 0;
        }
    }
}
