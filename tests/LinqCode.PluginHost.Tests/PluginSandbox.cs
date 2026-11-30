using System.Text.Json;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.PluginHost;

namespace LinqCode.PluginHost.Tests;

/// <summary>临时插件目录与宿主工厂；每个测试独立目录，卸载后删除尽力而为。</summary>
internal sealed class PluginSandbox : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _base;

    public PluginSandbox()
    {
        _base = Path.Combine(Path.GetTempPath(), "lp-plugin-tests", Guid.NewGuid().ToString("N"));
        PluginsRoot = Path.Combine(_base, "plugins");
        DataRoot = Path.Combine(_base, "data");
        StateRoot = Path.Combine(_base, "state");
        Directory.CreateDirectory(PluginsRoot);
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(StateRoot);
    }

    public string PluginsRoot { get; }

    public string DataRoot { get; }

    public string StateRoot { get; }

    /// <summary>
    /// 测试插件程序集的路径。
    /// <para>
    /// 配置目录名不能写死 <c>debug</c>：CI 用 <c>-c Release</c> 构建，写死会让 PluginHost
    /// 的五十多条用例一起抛 <see cref="FileNotFoundException"/>。本地一直没暴露，是因为
    /// 工作区里留着上一次 debug 构建的产物。
    /// </para>
    /// </summary>
    public static string TestPluginAssembly
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
                 directory is not null;
                 directory = directory.Parent)
            {
                var root = Path.Combine(directory.FullName, "artifacts", "bin", "LinqCode.TestPlugins");
                if (!Directory.Exists(root))
                {
                    continue;
                }

                var candidate = Path.Combine(root, ConfigurationName, "LinqCode.TestPlugins.dll");
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                // 兜底：配置名对不上时，任意配置下的同名产物都能用——测试只关心插件
                // 程序集的存在，不关心它是哪次构建出来的。
                var any = Directory
                    .GetFiles(root, "LinqCode.TestPlugins.dll", SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (any is not null)
                {
                    return any;
                }
            }

            throw new FileNotFoundException("未找到测试插件程序集 LinqCode.TestPlugins.dll");
        }
    }

    /// <summary>配置目录名（debug / release），从自身输出目录向上取。</summary>
    public static string ConfigurationName
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
                 directory is not null;
                 directory = directory.Parent)
            {
                if (string.Equals(directory.Name, "debug", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(directory.Name, "release", StringComparison.OrdinalIgnoreCase))
                {
                    return directory.Name;
                }
            }

            return "debug";
        }
    }

    public string AddPlugin(
        string directoryName,
        string entryType,
        string id,
        string? name = null,
        string[]? capabilities = null,
        string[]? permissions = null,
        string apiVersion = "1.0",
        string version = "1.0.0",
        string requiresHost = ">=1.0 <2.0",
        (string Id, string Range)[]? dependencies = null,
        string entryAssembly = "LinqCode.TestPlugins.dll",
        string? root = null,
        int manifestVersion = 1,
        string kind = "assembly",
        string unload = "manual",
        string[]? activation = null,
        (string Kind, string Id, string? TextKey)[]? contributions = null)
    {
        var directory = Path.Combine(root ?? PluginsRoot, directoryName);
        Directory.CreateDirectory(directory);
        var assemblyPath = Path.Combine(directory, "LinqCode.TestPlugins.dll");
        if (!File.Exists(assemblyPath))
        {
            File.Copy(TestPluginAssembly, assemblyPath);
        }

        var manifest = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["name"] = name ?? id,
            ["version"] = version,
            ["apiVersion"] = apiVersion,
            ["entryAssembly"] = entryAssembly,
            ["entryType"] = entryType,
            ["capabilities"] = capabilities ?? ["commands"],
            ["permissions"] = permissions ?? [],
            ["requires"] = new Dictionary<string, string>
            {
                ["host"] = requiresHost,
                ["runtime"] = "net10.0",
            },
        };

        if (manifestVersion > 1)
        {
            manifest["manifestVersion"] = manifestVersion;
            manifest["kind"] = kind;
            manifest["unload"] = unload;
        }

        if (activation is not null)
        {
            manifest["activation"] = activation;
        }

        if (contributions is not null)
        {
            manifest["contributions"] = contributions
                .Select(contribution => new Dictionary<string, string?>
                {
                    ["kind"] = contribution.Kind,
                    ["id"] = contribution.Id,
                    ["textKey"] = contribution.TextKey,
                })
                .ToArray();
        }

        if (dependencies is { Length: > 0 })
        {
            manifest["dependencies"] = dependencies
                .Select(dependency => new Dictionary<string, string>
                {
                    ["id"] = dependency.Id,
                    ["version"] = dependency.Range,
                })
                .ToArray();
        }

        WriteManifest(directory, manifest);
        return directory;
    }

    /// <summary>建一个 kind=process 的插件目录：拷入测试可执行文件并写清单。</summary>
    public string AddProcessPlugin(
        string directoryName,
        string id,
        (string Kind, string Id, string? TextKey)[]? contributions = null,
        string[]? permissions = null,
        string[]? capabilities = null,
        string[]? activation = null,
        string? entryExecutable = null,
        int manifestVersion = 2)
    {
        var directory = Path.Combine(PluginsRoot, directoryName);
        Directory.CreateDirectory(directory);
        var executable = entryExecutable ?? CopyProcessPluginFiles(directory);

        var manifest = new Dictionary<string, object?>
        {
            ["manifestVersion"] = manifestVersion,
            ["id"] = id,
            ["name"] = id,
            ["version"] = "1.0.0",
            ["apiVersion"] = "1.0",
            ["kind"] = "process",
            ["unload"] = "manual",
            ["entryExecutable"] = executable,
            ["activation"] = activation ?? ["onStartup"],
            ["capabilities"] = capabilities ?? ["commands"],
            ["permissions"] = permissions ?? ["process"],
            ["requires"] = new Dictionary<string, string>
            {
                ["host"] = ">=1.0 <2.0",
                ["runtime"] = "net10.0",
            },
        };

        if (contributions is not null)
        {
            manifest["contributions"] = contributions
                .Select(contribution => new Dictionary<string, string?>
                {
                    ["kind"] = contribution.Kind,
                    ["id"] = contribution.Id,
                    ["textKey"] = contribution.TextKey ?? contribution.Id,
                })
                .ToArray();
        }

        WriteManifest(directory, manifest);
        return directory;
    }

    /// <summary>测试进程插件自带的命令集；清单声明必须与它一致，否则触发 PLG019。</summary>
    public static (string Kind, string Id, string? TextKey)[] ProcessPluginCommands { get; } =
    [
        ("commands", "echo", null),
        ("commands", "fail", null),
        ("commands", "block", null),
        ("commands", "crash", null),
        ("commands", "uppercase", null),
    ];

    /// <summary>把 LinqCode.TestProcessPlugin 的构建产物整目录拷进插件目录，返回可执行文件名。</summary>
    private static string CopyProcessPluginFiles(string directory)
    {
        var source = ProcessPluginOutputDirectory();
        string? executable = null;
        foreach (var file in Directory.GetFiles(source))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            File.Copy(file, Path.Combine(directory, name), overwrite: true);
            if (name.Equals("LinqCode.TestProcessPlugin.exe", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("LinqCode.TestProcessPlugin", StringComparison.Ordinal))
            {
                executable = name;
            }
        }

        return executable ??
               throw new FileNotFoundException("未找到测试进程插件可执行文件 LinqCode.TestProcessPlugin");
    }

    private static string ProcessPluginOutputDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var bin = Path.Combine(directory.FullName, "artifacts", "bin", "LinqCode.TestProcessPlugin");
            if (!Directory.Exists(bin))
            {
                continue;
            }

            var direct = Path.Combine(bin, ConfigurationName);
            if (File.Exists(Path.Combine(direct, "LinqCode.TestProcessPlugin.dll")))
            {
                return direct;
            }

            var any = Directory
                .GetDirectories(bin)
                .FirstOrDefault(path => File.Exists(Path.Combine(path, "LinqCode.TestProcessPlugin.dll")));
            if (any is not null)
            {
                return any;
            }
        }

        throw new DirectoryNotFoundException("未找到测试进程插件产物目录");
    }

    public string WriteRawManifest(string content)
    {
        var directory = Path.Combine(PluginsRoot, "raw-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "plugin.json"), content);
        return directory;
    }

    public static void WriteManifest(string directory, IReadOnlyDictionary<string, object?> manifest) =>
        File.WriteAllText(
            Path.Combine(directory, "plugin.json"),
            JsonSerializer.Serialize(manifest, JsonOptions));

    public PluginHostOptions CreateOptions(
        IPluginPermissionPrompt? prompt = null,
        TimeSpan? initializeTimeout = null,
        bool requirePermissionConfirm = true,
        IReadOnlyList<string>? roots = null,
        IErrorReporter? reporter = null,
        IContributionRegistry? contributions = null,
        TimeSpan? processCommandTimeout = null,
        bool enabled = true,
        LinqCode.PluginHost.Discovery.PluginDiscoveryCache? discoveryCache = null)
    {
        return new PluginHostOptions
        {
            PluginRoots = roots ?? [PluginsRoot],
            DataRoot = DataRoot,
            StateRoot = StateRoot,
            PermissionPrompt = prompt,
            RequirePermissionConfirm = requirePermissionConfirm,
            InitializeTimeout = initializeTimeout ?? TimeSpan.FromSeconds(10),
            ProcessCommandTimeout = processCommandTimeout ?? TimeSpan.FromSeconds(30),
            Reporter = reporter,
            Contributions = contributions,
            Enabled = enabled,
            DiscoveryCache = discoveryCache,
        };
    }

    public PluginHost CreateHost(
        IPluginPermissionPrompt? prompt = null,
        TimeSpan? initializeTimeout = null,
        bool requirePermissionConfirm = true,
        IReadOnlyList<string>? roots = null,
        IErrorReporter? reporter = null,
        IContributionRegistry? contributions = null,
        TimeSpan? processCommandTimeout = null,
        bool enabled = true)
    {
        return new PluginHost(CreateOptions(
            prompt,
            initializeTimeout,
            requirePermissionConfirm,
            roots,
            reporter,
            contributions,
            processCommandTimeout,
            enabled));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_base, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

internal sealed class StubPermissionPrompt : IPluginPermissionPrompt
{
    private readonly PluginPermissionDecision _decision;

    public StubPermissionPrompt(PluginPermissionDecision decision = PluginPermissionDecision.Allowed)
    {
        _decision = decision;
    }

    public int Calls { get; private set; }

    public PluginPermissions? LastRequested { get; private set; }

    public Task<PluginPermissionDecision> RequestAsync(
        PluginPermissionRequest request,
        CancellationToken cancellationToken)
    {
        Calls++;
        LastRequested = request.Permissions;
        return Task.FromResult(_decision);
    }
}
