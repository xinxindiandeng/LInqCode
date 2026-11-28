using System.Xml.Linq;
using LinqCode.PluginHost.Loading;
using Xunit;

namespace LinqCode.Architecture.Tests;

public sealed class ArchitectureTests
{
    private static readonly string RepositoryRoot = FindRepositoryRoot();

    [Fact]
    public void CoreHasNoProjectReferences()
    {
        var references = ReadProjectReferences("src/LinqCode.Core/LinqCode.Core.csproj");
        Assert.Empty(references);
    }

    [Fact]
    public void UiDoesNotReferenceRuntimeOrHost()
    {
        var references = ReadProjectReferences("src/LinqCode.UI/LinqCode.UI.csproj");
        Assert.DoesNotContain("LinqCode.Runtime", references);
        Assert.DoesNotContain("LinqCode.Host", references);
        Assert.DoesNotContain("LinqCode.Extensibility", references);
        Assert.DoesNotContain("LinqCode.PluginHost", references);
        Assert.DoesNotContain("LinqCode.Debugger", references);
        Assert.DoesNotContain("LinqCode.Modularity", references);
        Assert.DoesNotContain("LinqCode.Diagnostics", references);
    }

    [Fact]
    public void DebuggerOnlyDependsOnAbstractions()
    {
        var references = ReadProjectReferences("src/LinqCode.Debugger/LinqCode.Debugger.csproj");
        Assert.Equal(["LinqCode.Abstractions"], references);
    }

    [Fact]
    public void ExtensibilityDoesNotReferenceUiHostOrRuntime()
    {
        var references = ReadProjectReferences("src/LinqCode.Extensibility/LinqCode.Extensibility.csproj");
        Assert.DoesNotContain("LinqCode.UI", references);
        Assert.DoesNotContain("LinqCode.Host", references);
        Assert.DoesNotContain("LinqCode.Runtime", references);
    }

    [Fact]
    public void HostDoesNotReferenceUi()
    {
        var references = ReadProjectReferences("src/LinqCode.Host/LinqCode.Host.csproj");
        Assert.DoesNotContain("LinqCode.UI", references);
    }

    [Fact]
    public void PluginHostDoesNotReferenceUiRuntimeOrHost()
    {
        var references = ReadProjectReferences("src/LinqCode.PluginHost/LinqCode.PluginHost.csproj");
        Assert.DoesNotContain("LinqCode.UI", references);
        Assert.DoesNotContain("LinqCode.Runtime", references);
        Assert.DoesNotContain("LinqCode.Host", references);
        Assert.DoesNotContain("LinqCode.Debugger", references);
        Assert.DoesNotContain("LinqCode.Modularity", references);
        Assert.DoesNotContain("LinqCode.Diagnostics", references);
    }

    [Fact]
    public void ModularityOnlyDependsOnAbstractions()
    {
        var references = ReadProjectReferences("src/LinqCode.Modularity/LinqCode.Modularity.csproj");
        Assert.Equal(["LinqCode.Abstractions"], references);
    }

    [Fact]
    public void AiOnlyDependsOnAbstractions()
    {
        var references = ReadProjectReferences("src/LinqCode.AI/LinqCode.AI.csproj");
        Assert.Equal(["LinqCode.Abstractions"], references);
    }

    [Fact]
    public void UiDoesNotReferenceAiImplementation()
    {
        var references = ReadProjectReferences("src/LinqCode.UI/LinqCode.UI.csproj");
        Assert.DoesNotContain("LinqCode.AI", references);
    }

    [Fact]
    public void SharedContractPolicyCoversPluginSdkAndContractClosure()
    {
        var policy = SharedContractPolicy.AssemblyNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var roots = new[] { "LinqCode.Extensibility", "LinqCode.Protocol", "LinqCode.Diagnostics", "LinqCode.Abstractions" };
        var closure = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>(roots);

        while (pending.TryPop(out var project))
        {
            foreach (var reference in ReadProjectReferences($"src/{project}/{project}.csproj"))
            {
                if (closure.Add(reference))
                {
                    pending.Push(reference);
                }
            }
        }

        foreach (var contractProject in closure)
        {
            Assert.Contains(contractProject, policy);
        }

        foreach (var sharedProject in policy.Where(name => name.StartsWith("LinqCode.", StringComparison.Ordinal)))
        {
            Assert.Contains(sharedProject, closure);
        }
    }

    [Fact]
    public void AppReferencesModularity()
    {
        var references = ReadProjectReferences("src/LinqCode.App/LinqCode.App.csproj");
        Assert.Contains("LinqCode.Modularity", references);
    }

    [Fact]
    public void AppRegistersAiModule()
    {
        var references = ReadProjectReferences("src/LinqCode.App/LinqCode.App.csproj");
        Assert.Contains("LinqCode.AI", references);
    }

    [Fact]
    public void AppIsTheOnlyCompositionRoot()
    {
        var references = ReadProjectReferences("src/LinqCode.App/LinqCode.App.csproj");
        Assert.Contains("LinqCode.UI", references);
        Assert.Contains("LinqCode.Runtime", references);
        Assert.Contains("LinqCode.Host", references);
        Assert.Contains("LinqCode.Debugger", references);
    }

    [Fact]
    public void AppPublishConfigurationExcludesSymbolsAndUpstreamSamples()
    {
        var path = Path.Combine(RepositoryRoot, "src", "LinqCode.App", "LinqCode.App.csproj");
        var document = XDocument.Load(path);

        var publishSymbols = document.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "CopyOutputSymbolsToPublishDirectory")?.Value;
        Assert.Equal("false", publishSymbols);

        var includes = document.Descendants()
            .Where(element => element.Name.LocalName == "None")
            .Select(element => element.Attribute("Include")?.Value?.Replace('\\', '/'))
            .Where(value => value is not null)
            .ToArray();
        Assert.Contains("../../samples/*.linq", includes);
        Assert.DoesNotContain(includes, value => value!.Contains("samples/**", StringComparison.Ordinal));
        Assert.DoesNotContain(includes, value => value!.Contains("示例库导出.zip", StringComparison.Ordinal));

        var targets = document.Descendants()
            .Where(element => element.Name.LocalName == "Target")
            .Select(element => element.Attribute("Name")?.Value)
            .Where(value => value is not null)
            .ToArray();
        Assert.Contains("CopySamplePluginsToPublish", targets);
        Assert.Contains("TrimPublishPayload", targets);
    }

    [Fact]
    public void ArcUiDoesNotReferenceWpfUiOrApp()
    {
        // 两个前端是平行关系：Arc 版只许接服务层，不许绕过它去引用 WPF 版的界面或组合根。
        var references = ReadProjectReferences("src/LinqCode.Arc/LinqCode.Arc.csproj");

        Assert.DoesNotContain("LinqCode.UI", references);
        Assert.DoesNotContain("LinqCode.App", references);
        Assert.DoesNotContain("LinqCode.Host", references);
    }

    [Fact]
    public void ArcUiReachesFunctionalityThroughTheServiceLayer()
    {
        // ui + 服务 + 插件 + 内核：界面只认识服务层与契约层。
        // 少了 LinqCode.Arc.Services 说明它开始自己装配内核；多出 LinqCode.Runtime / LinqCode.Modularity / LinqCode.PluginHost
        // 说明有人绕过服务层直接拿实现——两条都会让「界面只负责画」这句话不再成立。
        var references = ReadProjectReferences("src/LinqCode.Arc/LinqCode.Arc.csproj");

        Assert.Contains("LinqCode.Arc.Services", references);
        Assert.Contains("LinqCode.Abstractions", references);

        Assert.DoesNotContain("LinqCode.Core", references);
        Assert.DoesNotContain("LinqCode.Runtime", references);
        Assert.DoesNotContain("LinqCode.Modularity", references);
        Assert.DoesNotContain("LinqCode.PluginHost", references);
        Assert.DoesNotContain("LinqCode.Diagnostics", references);
        Assert.DoesNotContain("LinqCode.Debugger", references);
        Assert.DoesNotContain("LinqCode.Extensibility", references);
        Assert.DoesNotContain("LinqCode.Platform.Abstractions", references);
        Assert.DoesNotContain("LinqCode.Platform.Windows", references);
    }

    [Fact]
    public void ArcServiceLayerConnectsKernelAndPlugins()
    {
        // 服务层是唯一同时接内核与插件的地方：往上是界面，往下是编译执行与模块宿主。
        var references = ReadProjectReferences("src/LinqCode.Arc.Services/LinqCode.Arc.Services.csproj");

        Assert.Contains("LinqCode.Runtime", references);
        Assert.Contains("LinqCode.Modularity", references);
        Assert.Contains("LinqCode.PluginHost", references);
        Assert.Contains("LinqCode.Platform.Abstractions", references);
        // 调试器与编译执行同属内核侧：界面经服务层拿到会话，不直接认识 DAP。
        Assert.Contains("LinqCode.Debugger", references);

        // 反过来不许回头引用界面：服务层一旦认识 Avalonia，就再也回不到「可被 WPF 版复用」。
        Assert.DoesNotContain("LinqCode.Arc", references);
        Assert.DoesNotContain("LinqCode.UI", references);
        Assert.DoesNotContain("LinqCode.App", references);
    }

    [Fact]
    public void ArcFrontendTargetsPortableFramework()
    {
        // 跨平台的硬判据：TFM 必须是 net10.0。写成 net10.0-windows 就再也引用不到非 Windows 的运行时，
        // Avalonia 的跨平台能力在项目文件这一行就被作废了。
        Assert.Equal("net10.0", ReadTargetFramework("src/LinqCode.Arc/LinqCode.Arc.csproj"));
        Assert.Equal("net10.0", ReadTargetFramework("src/LinqCode.Arc.Services/LinqCode.Arc.Services.csproj"));
    }

    [Fact]
    public void ArcFrontendAvoidsPlatformSpecificApis()
    {
        // 只看代码行，注释里提到这些名字不算——文档需要解释「为什么不用」，那正是知识。
        string[] forbidden =
        [
            "DllImport",              // 平台专有的 P/Invoke
            "LibraryImport",
            "Microsoft.Win32",        // 注册表、OpenFileDialog
            "RegistryKey",
            "System.Security.Cryptography.ProtectedData", // DPAPI
            "new Mutex",              // 命名互斥体（单实例改成锁文件）
            "LinqCode.Platform.Windows",    // net10.0-windows 工程，便携前端引用不了
            "Segoe",                  // Windows 自带字体，用作图标或正文在 macOS/Linux 上直接缺字
            "Avalonia.Win32",
            "System.Windows.Forms",
        ];

        var offenders = new List<string>();
        foreach (var (file, line, text) in ReadCodeLines("src/LinqCode.Arc"))
        {
            foreach (var token in forbidden)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    offenders.Add($"{file}:{line} {token} → {text.Trim()}");
                }
            }
        }

        Assert.True(
            offenders.Count == 0,
            "界面里出现了平台专有调用：\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void ArcServiceLayerAvoidsPlatformSpecificApis()
    {
        // 服务层同理：它要能在三个系统上跑，平台差异只能经 LinqCode.Platform.Abstractions 进来。
        string[] forbidden = ["DllImport", "LibraryImport", "Microsoft.Win32", "new Mutex", "LinqCode.Platform.Windows"];

        var offenders = new List<string>();
        foreach (var (file, line, text) in ReadCodeLines("src/LinqCode.Arc.Services"))
        {
            foreach (var token in forbidden)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    offenders.Add($"{file}:{line} {token} → {text.Trim()}");
                }
            }
        }

        Assert.True(offenders.Count == 0, "服务层出现了平台专有调用：\n" + string.Join("\n", offenders));
    }

    private static string? ReadTargetFramework(string relativePath)
    {
        var path = Path.Combine(RepositoryRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path), $"找不到项目文件：{path}");

        return XDocument.Load(path)
            .Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "TargetFramework")?.Value.Trim();
    }

    /// <summary>
    /// 逐行给出来源（文件 / 行号 / 代码）。注释行整行丢弃，避免「文档里解释了某个 API」被当成违规。
    /// </summary>
    private static IEnumerable<(string File, int Line, string Text)> ReadCodeLines(string relativeDirectory)
    {
        var directory = Path.Combine(RepositoryRoot, relativeDirectory.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(Directory.Exists(directory), $"找不到目录：{directory}");

        var files = Directory
            .EnumerateFiles(directory, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
            // 生成物不参与：obj 下的 *.g.cs 是工具写的，人改不了。
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                var text = lines[index];
                var trimmed = text.TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal)
                    || trimmed.StartsWith("///", StringComparison.Ordinal)
                    || trimmed.StartsWith('*')
                    || trimmed.StartsWith("<!--", StringComparison.Ordinal))
                {
                    continue;
                }

                yield return (Path.GetRelativePath(RepositoryRoot, file), index + 1, text);
            }
        }
    }

    private static IReadOnlyList<string> ReadProjectReferences(string relativePath)
    {
        var path = Path.Combine(RepositoryRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path), $"找不到项目文件：{path}");

        return XDocument.Load(path)
            .Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Path.GetFileNameWithoutExtension(value!.Replace('\\', Path.DirectorySeparatorChar)))
            .ToArray();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "LinqCode.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("无法定位仓库根目录（LinqCode.sln）。");
    }
}
