using LinqCode.Abstractions.Debugging;
using LinqCode.Debugger.Dap;
using Xunit;

namespace LinqCode.Debugger.Tests;

public sealed class NetCoreDbgLocatorTests : IDisposable
{
    private static readonly string FileName = OperatingSystem.IsWindows() ? "netcoredbg.exe" : "netcoredbg";

    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "LpLocatorTests",
        Guid.NewGuid().ToString("N"));

    private string? _asciiRoot;

    public NetCoreDbgLocatorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var directory in new[] { _root, _asciiRoot })
        {
            try
            {
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    [Fact]
    public void ResolveUsesConfiguredDirectory()
    {
        var nested = Path.Combine(_root, "adapter");
        Directory.CreateDirectory(nested);
        var file = Path.Combine(nested, FileName);
        File.WriteAllText(file, string.Empty);

        Assert.Equal(Path.GetFullPath(file), NetCoreDbgLocator.Resolve(nested));
    }

    [Fact]
    public void ResolveUsesConfiguredExecutable()
    {
        var file = Path.Combine(_root, FileName);
        File.WriteAllText(file, string.Empty);

        Assert.Equal(Path.GetFullPath(file), NetCoreDbgLocator.Resolve(file));
    }

    [Fact]
    public void FindInExtensionRootPrefersCSharpExtensions()
    {
        var newerCSharp = CreateExtension("muhammad-sammy.csharp-2.0.0");
        var olderCSharp = CreateExtension("ms-dotnettools.csharp-1.0.0");
        var other = CreateExtension("someone.other-9.0.0");

        var found = NetCoreDbgLocator.FindInExtensionRoot(_root, FileName).ToArray();

        Assert.Equal(
            [
                AdapterPath(newerCSharp),
                AdapterPath(olderCSharp),
                AdapterPath(other),
            ],
            found);
    }

    [Fact]
    public void FindInExtensionRootIgnoresExtensionsWithoutAdapter()
    {
        Directory.CreateDirectory(Path.Combine(_root, "someone.other-1.0.0"));

        Assert.Empty(NetCoreDbgLocator.FindInExtensionRoot(_root, FileName));
    }

    [Fact]
    public void FindInExtensionRootReturnsEmptyForMissingRoot()
    {
        Assert.Empty(NetCoreDbgLocator.FindInExtensionRoot(Path.Combine(_root, "missing"), FileName));
    }

    [Fact]
    public void ResolveFindsAdapterInPackagedDirectory()
    {
        var nested = Path.Combine(_root, NetCoreDbgLocator.PackagedDirectoryName);
        Directory.CreateDirectory(nested);
        var file = Path.Combine(nested, FileName);
        File.WriteAllText(file, string.Empty);

        Assert.Equal(Path.GetFullPath(file), NetCoreDbgLocator.Resolve(baseDirectory: _root));
    }

    [Fact]
    public void ResolvePrefersPackagedDirectoryOverBaseRoot()
    {
        var nested = Path.Combine(_root, NetCoreDbgLocator.PackagedDirectoryName);
        Directory.CreateDirectory(nested);
        var packaged = Path.Combine(nested, FileName);
        File.WriteAllText(packaged, string.Empty);
        File.WriteAllText(Path.Combine(_root, FileName), string.Empty);

        Assert.Equal(Path.GetFullPath(packaged), NetCoreDbgLocator.Resolve(baseDirectory: _root));
    }

    [Fact]
    public void ResolveUsesConfiguredPathBeforePackagedDirectory()
    {
        var nested = Path.Combine(_root, NetCoreDbgLocator.PackagedDirectoryName);
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, FileName), string.Empty);

        var explicitDirectory = Path.Combine(_root, "custom");
        Directory.CreateDirectory(explicitDirectory);
        var explicitFile = Path.Combine(explicitDirectory, FileName);
        File.WriteAllText(explicitFile, string.Empty);

        Assert.Equal(Path.GetFullPath(explicitFile), NetCoreDbgLocator.Resolve(explicitFile, _root));
    }

    [Fact]
    public void SearchPathsListsPackagedCandidatesInOrder()
    {
        var paths = NetCoreDbgLocator.SearchPaths(baseDirectory: _root);

        Assert.Contains(paths, path => string.Equals(
            path,
            Path.Combine(_root, NetCoreDbgLocator.PackagedDirectoryName, FileName),
            StringComparison.OrdinalIgnoreCase));
        Assert.Contains(paths, path => string.Equals(
            path,
            Path.Combine(_root, FileName),
            StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MissingMessagePointsAtFetchScriptAndShim()
    {
        var message = NetCoreDbgLocator.MissingAdapterMessage;

        Assert.Contains("fetch-netcoredbg.ps1", message, StringComparison.Ordinal);
        Assert.Contains("dbgshim.dll", message, StringComparison.Ordinal);
        // 官方 zip 并不带 LICENSE，旧文案要求「保留 LICENSE」会让人以为解压错了。
        Assert.DoesNotContain("保留 LICENSE", message, StringComparison.Ordinal);
    }

    [Fact]
    public void AdapterStartFailureHintExplainsEFailAndDiagnosticsSwitch()
    {
        var hint = DebugMessages.AdapterStartFailedHint;

        // 提示里点到的两个开关必须真的存在，否则等于让用户去设一个没人读的变量。
        Assert.Contains(NetCoreDbgLocator.EnvironmentVariable, hint, StringComparison.Ordinal);
        Assert.Contains(NetCoreDbgLocator.LogEnvironmentVariable, hint, StringComparison.Ordinal);
        Assert.Contains("0x80004005", hint, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnosticSwitchesKeepTheirDocumentedNames()
    {
        // 这两个名字同时出现在运维手册与发布脚本里，改名会让排障话术失效。
        Assert.Equal("LINQCODE_NETCOREDBG_PATH", NetCoreDbgLocator.EnvironmentVariable);
        Assert.Equal("LINQCODE_DEBUG_ADAPTER_LOG", NetCoreDbgLocator.LogEnvironmentVariable);
        Assert.Equal("netcoredbg", NetCoreDbgLocator.PackagedDirectoryName);
    }

    [Fact]
    public void ResolveRunnableKeepsAsciiAdapterInPlace()
    {
        // ASCII 路径不需要镜像：镜像是有成本的（复制整个目录），不能顺手就做。
        var ascii = CreateAsciiRoot();
        var file = CreateAdapter(ascii, "ascii");

        var runnable = NetCoreDbgLocator.ResolveRunnable(file, relocationRoot: Path.Combine(ascii, "cache"));

        Assert.Equal(Path.GetFullPath(file), runnable);
        Assert.False(Directory.Exists(Path.Combine(ascii, "cache")));
    }

    [Fact]
    public void ResolveRunnableMirrorsAdapterOutOfNonAsciiDirectory()
    {
        // netcoredbg 在中文目录下必然握手失败，所以解析结果必须是 ASCII 路径，且整目录都在。
        var ascii = CreateAsciiRoot();
        var sourceDirectory = Path.Combine(ascii, "学习demo", "netcoredbg");
        Directory.CreateDirectory(sourceDirectory);
        var source = Path.Combine(sourceDirectory, FileName);
        File.WriteAllText(source, "adapter");
        File.WriteAllText(Path.Combine(sourceDirectory, "dbgshim.dll"), "shim");
        Directory.CreateDirectory(Path.Combine(sourceDirectory, "runtimes"));
        File.WriteAllText(Path.Combine(sourceDirectory, "runtimes", "extra.dll"), "extra");

        var runnable = NetCoreDbgLocator.ResolveRunnable(
            source,
            relocationRoot: Path.Combine(ascii, "cache"));

        Assert.NotNull(runnable);
        Assert.False(NetCoreDbgLocator.NeedsRelocation(runnable));
        Assert.True(File.Exists(runnable));
        Assert.Equal("adapter", File.ReadAllText(runnable));

        // 适配器不是单文件：dbgshim.dll 与托管部件都在同目录，少一个就跑不起来。
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(runnable)!, "dbgshim.dll")));
        Assert.True(
            File.Exists(Path.Combine(Path.GetDirectoryName(runnable)!, "runtimes", "extra.dll")));
    }

    [Fact]
    public void ResolveRunnableReusesExistingMirror()
    {
        var ascii = CreateAsciiRoot();
        var sourceDirectory = Path.Combine(ascii, "中文", "netcoredbg");
        Directory.CreateDirectory(sourceDirectory);
        var source = Path.Combine(sourceDirectory, FileName);
        File.WriteAllText(source, "first");
        var cache = Path.Combine(ascii, "cache");

        var first = NetCoreDbgLocator.ResolveRunnable(source, relocationRoot: cache);
        // 源被改动后仍复用已有镜像：第二次调试不该再复制一遍整个目录。
        File.WriteAllText(source, "second");
        var second = NetCoreDbgLocator.ResolveRunnable(source, relocationRoot: cache);

        Assert.Equal(first, second);
        Assert.Equal("first", File.ReadAllText(second!));
    }

    [Fact]
    public void NeedsRelocationDetectsNonAsciiCharacters()
    {
        Assert.False(NetCoreDbgLocator.NeedsRelocation(@"C:\Lp\netcoredbg\netcoredbg.exe"));
        Assert.True(NetCoreDbgLocator.NeedsRelocation(@"G:\学习demo\LinqPadDemo\netcoredbg\netcoredbg.exe"));
        Assert.True(NetCoreDbgLocator.NeedsRelocation(@"C:\Users\张三\AppData\Local\netcoredbg.exe"));
    }

    /// <summary>
    /// 测试机上的 TEMP 本身可能就在中文目录（本仓库就在 <c>G:\学习demo\...</c>），
    /// 那样「ASCII 路径不镜像」这类断言会自相矛盾。这里专门要一个纯 ASCII 的临时根。
    /// </summary>
    private string CreateAsciiRoot()
    {
        if (_asciiRoot is not null)
        {
            return _asciiRoot;
        }

        string[] candidates =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Path.GetPathRoot(Path.GetTempPath())!,
        ];

        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate) || NetCoreDbgLocator.NeedsRelocation(candidate))
            {
                continue;
            }

            var root = Path.Combine(candidate, "LpLocatorAsciiTests", Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            _asciiRoot = root;
            return root;
        }

        throw new InvalidOperationException("找不到可写的纯 ASCII 临时目录。");
    }

    private string CreateAdapter(string parent, string name)
    {
        var directory = Path.Combine(parent, name);
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, FileName);
        File.WriteAllText(file, string.Empty);
        return file;
    }

    private string CreateExtension(string name)
    {
        var directory = Path.Combine(_root, name);
        var adapter = Path.Combine(directory, ".debugger", "netcoredbg");
        Directory.CreateDirectory(adapter);
        File.WriteAllText(Path.Combine(adapter, FileName), string.Empty);
        return directory;
    }

    private static string AdapterPath(string extension) =>
        Path.Combine(extension, ".debugger", "netcoredbg", FileName);
}
