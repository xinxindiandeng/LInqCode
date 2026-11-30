using System.Buffers.Binary;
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

        // base root 下的同名候选在 Unix 上构造不出来：PackagedDirectoryName 与 FileName 都是
        // "netcoredbg"，同一个路径不能既是目录又是文件（Windows 上多了 .exe 后缀才不撞名）。
        // Windows 写出来是为了验「打包目录优先于根目录直接放的文件」。
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(Path.Combine(_root, FileName), string.Empty);
        }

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
    public void MissingMessagePointsAtTheArtifactForThisPlatform()
    {
        var artifact = NetCoreDbgArtifact.Current;
        var message = NetCoreDbgLocator.MissingAdapterMessage;

        Assert.Contains("fetch-netcoredbg.ps1", message, StringComparison.Ordinal);
        // 官方 zip 并不带 LICENSE，旧文案要求「保留 LICENSE」会让人以为解压错了。
        Assert.DoesNotContain("保留 LICENSE", message, StringComparison.Ordinal);

        if (!artifact.IsSupported)
        {
            // Intel Mac：上游没有构建，文案必须说清「没有」而不是让用户去下另一个平台的包。
            Assert.Contains(artifact.RuntimeIdentifier, message, StringComparison.Ordinal);
            Assert.Contains("没有官方", message, StringComparison.Ordinal);
            return;
        }

        // 文案里点到的文件名必须就是本平台产物里的名字，否则用户照做还是失败。
        Assert.Contains(artifact.ShimFileName, message, StringComparison.Ordinal);
        Assert.Contains(artifact.AdapterFileName, message, StringComparison.Ordinal);
        Assert.Contains(artifact.ArchiveName, message, StringComparison.Ordinal);
    }

    [Fact]
    public void AdapterFileNameFollowsThePlatform()
    {
        Assert.Equal(NetCoreDbgArtifact.Current.AdapterFileName, NetCoreDbgLocator.AdapterFileName);
        Assert.Equal(OperatingSystem.IsWindows(), NetCoreDbgLocator.AdapterFileName.EndsWith(".exe", StringComparison.Ordinal));
    }

    [Fact]
    public void ArtifactTableMatchesUpstreamReleaseAssets()
    {
        // 这张表决定了「找什么文件、让用户下什么包」，写错就是往包里塞错平台的二进制。
        var win = NetCoreDbgArtifact.For("win-x64");
        Assert.Equal("netcoredbg.exe", win.AdapterFileName);
        Assert.Equal("dbgshim.dll", win.ShimFileName);
        Assert.Equal("netcoredbg-win64.zip", win.ArchiveName);

        var linux = NetCoreDbgArtifact.For("linux-x64");
        Assert.Equal("netcoredbg", linux.AdapterFileName);
        Assert.Equal("libdbgshim.so", linux.ShimFileName);
        Assert.Equal("netcoredbg-linux-amd64.tar.gz", linux.ArchiveName);

        var linuxArm = NetCoreDbgArtifact.For("linux-arm64");
        Assert.Equal("libdbgshim.so", linuxArm.ShimFileName);
        Assert.Equal("netcoredbg-linux-arm64.tar.gz", linuxArm.ArchiveName);

        var osx = NetCoreDbgArtifact.For("osx-arm64");
        Assert.Equal("libdbgshim.dylib", osx.ShimFileName);
        Assert.Equal("netcoredbg-osx-arm64.zip", osx.ArchiveName);

        // 3.2.0-1092 没有 Intel Mac 构建：不能假装支持，也不能拿 arm64 顶替。
        var osxIntel = NetCoreDbgArtifact.For("osx-x64");
        Assert.False(osxIntel.IsSupported);
        Assert.Equal(string.Empty, osxIntel.ArchiveName);

        Assert.False(NetCoreDbgArtifact.For("linux-musl-x64").IsSupported);

        // 官方没构建的 RID 也要按 RID 前缀回答文件名：旧实现按**宿主** OS 猜，
        // 于是在 Windows 上问 linux-musl 会答「netcoredbg.exe / dbgshim.dll」，
        // 一句给 Alpine 用户的提示会教他去下 Windows 的文件。
        var musl = NetCoreDbgArtifact.For("linux-musl-x64");
        Assert.Equal("netcoredbg", musl.AdapterFileName);
        Assert.Equal("libdbgshim.so", musl.ShimFileName);

        var winArm = NetCoreDbgArtifact.For("win-arm64");
        Assert.Equal("netcoredbg.exe", winArm.AdapterFileName);
        Assert.Equal("dbgshim.dll", winArm.ShimFileName);

        // maccatalyst 与 osx 同属 Mach-O 家族：新增的 mac 系 RID 也要指对 dylib。
        var catalyst = NetCoreDbgArtifact.For("maccatalyst-arm64");
        Assert.Equal("netcoredbg", catalyst.AdapterFileName);
        Assert.Equal("libdbgshim.dylib", catalyst.ShimFileName);
    }

    [Fact]
    public void AdapterNotExecutableMessageTellsHowToFixIt()
    {
        var message = DebugMessages.AdapterNotExecutable("/opt/netcoredbg/netcoredbg", "Permission denied");

        Assert.Contains("chmod +x", message, StringComparison.Ordinal);
        Assert.Contains("/opt/netcoredbg/netcoredbg", message, StringComparison.Ordinal);
        Assert.Contains("noexec", message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveRunnableOnlyMirrorsNonAsciiPathsOnWindows()
    {
        // 窄字符路径是 Windows API 的产物：Windows 必须镜像（上一个用例），
        // Unix 上镜像纯属白复制 9 MB，还会让同一个适配器在磁盘上出现两份。
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var ascii = CreateAsciiRoot();
        var sourceDirectory = Path.Combine(ascii, "学习demo", "netcoredbg");
        Directory.CreateDirectory(sourceDirectory);
        var source = Path.Combine(sourceDirectory, FileName);
        File.WriteAllText(source, "adapter");
        var cache = Path.Combine(ascii, "cache");

        var runnable = NetCoreDbgLocator.ResolveRunnable(source, relocationRoot: cache);

        Assert.Equal(Path.GetFullPath(source), runnable);
        Assert.False(Directory.Exists(cache));
    }

    [Fact]
    public void ResolveRunnableAddsMissingExecuteBitOnUnix()
    {
        // 从 Windows 拷过来、或 zip 解压丢了权限的安装：这里自愈，否则只在启动时报 Permission denied。
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = Path.Combine(_root, "adapter");
        Directory.CreateDirectory(directory);
        var adapter = Path.Combine(directory, FileName);
        File.WriteAllText(adapter, "adapter");
        File.SetUnixFileMode(adapter, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var runnable = NetCoreDbgLocator.ResolveRunnable(adapter);

        Assert.Equal(Path.GetFullPath(adapter), runnable);
        var mode = File.GetUnixFileMode(adapter);
        Assert.True(mode.HasFlag(UnixFileMode.UserExecute));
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

        if (!NetCoreDbgLocator.RequiresRelocation(source))
        {
            // Linux / macOS：UTF-8 路径 netcoredbg 照原样能用，所以不搬家，也不该建镜像目录。
            Assert.Equal(Path.GetFullPath(source), runnable);
            Assert.False(Directory.Exists(Path.Combine(ascii, "cache")));
            return;
        }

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

        if (!NetCoreDbgLocator.RequiresRelocation(source))
        {
            // 不搬家时两次都解析到源文件本身，读到的是最新内容——「复用镜像」在 Unix 上没有对象。
            Assert.Equal(Path.GetFullPath(source), first);
            Assert.Equal(first, second);
            Assert.Equal("second", File.ReadAllText(second!));
            return;
        }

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

    [Fact]
    public void ResolveRunnableRejectsBinaryForAnotherPlatform()
    {
        // 探测必须真的挂在解析链上：只测 AdapterBinaryProbe 的话，少一行调用照样全绿。
        var directory = Path.Combine(_root, "foreign");
        Directory.CreateDirectory(directory);
        var adapter = Path.Combine(directory, FileName);
        File.WriteAllBytes(adapter, OperatingSystem.IsWindows() ? ElfHeader() : PeHeader());

        var error = Assert.Throws<DebugSessionException>(() => NetCoreDbgLocator.ResolveRunnable(adapter));

        Assert.Equal(DebugErrorCodes.AdapterStartFailed, error.Code);
        // 文案必须说清「文件是哪个平台」：只说「无法启动」跟原来的 Exec format error 没区别。
        Assert.Contains(OperatingSystem.IsWindows() ? "Linux" : "Windows", error.Message, StringComparison.Ordinal);
    }

    /// <summary>最小 ELF 头：魔数 + 64 位小端 + e_machine = x86-64。</summary>
    private static byte[] ElfHeader() =>
    [
        0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        0x3E, 0,
    ];

    /// <summary>最小 PE 头：'MZ' + e_lfanew 指向的 'PE\0\0'（机器类型置 0 也不影响平台判定）。</summary>
    private static byte[] PeHeader()
    {
        var buffer = new byte[256];
        buffer[0] = (byte)'M';
        buffer[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(0x3C), 0x80);
        buffer[0x80] = (byte)'P';
        buffer[0x81] = (byte)'E';
        return buffer;
    }
}
