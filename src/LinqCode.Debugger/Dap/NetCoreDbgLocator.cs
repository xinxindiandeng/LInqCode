using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

/// <summary>解析 netcoredbg 位置：显式配置 → 环境变量 → 随包目录 → 编辑器扩展目录 → PATH。</summary>
public static class NetCoreDbgLocator
{
    public const string EnvironmentVariable = "LINQCODE_NETCOREDBG_PATH";

    /// <summary>
    /// 设成文件路径后，适配器会以 <c>--log=&lt;路径&gt;</c> 启动，把它自己的时序写下来。
    /// 适配器握手失败（0x80004005）时 DAP 只回一句错误码，只有这个文件能说清它卡在哪一步。
    /// </summary>
    public const string LogEnvironmentVariable = "LINQCODE_DEBUG_ADAPTER_LOG";

    /// <summary>随包目录名（相对程序根目录）。发布包与构建输出都按这个布局复制。</summary>
    public const string PackagedDirectoryName = "netcoredbg";

    /// <summary>缺失时的可操作提示。文案只有一份，两个前端与适配器共用。</summary>
    public const string MissingAdapterMessage = DebugMessages.NetCoreDbgMissing;

    private static readonly string[] ExtensionHosts =
    [
        ".vscode",
        ".vscode-insiders",
        ".cursor",
        ".trae",
        ".windsurf",
        ".qoder",
        ".qoder-cn",
    ];

    /// <summary>解析适配器可执行文件；找不到返回 <c>null</c>。</summary>
    /// <param name="configuredPath">显式配置路径（文件或目录）。</param>
    /// <param name="baseDirectory">程序根目录；测试可注入，默认取 <see cref="AppContext.BaseDirectory"/>。</param>
    public static string? Resolve(string? configuredPath = null, string? baseDirectory = null)
    {
        var fileName = AdapterFileName;
        foreach (var candidate in Candidates(configuredPath, baseDirectory, fileName))
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }

                if (Directory.Exists(candidate))
                {
                    var nested = Path.Combine(candidate, fileName);
                    if (File.Exists(nested))
                    {
                        return Path.GetFullPath(nested);
                    }
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }

    /// <summary>
    /// 按查找顺序返回全部候选路径（去重）。用于回答「到底找过哪里」——
    /// 只报「没找到」而不给路径，用户无法自查。
    /// </summary>
    public static IReadOnlyList<string> SearchPaths(string? configuredPath = null, string? baseDirectory = null)
    {
        var fileName = AdapterFileName;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var candidate in Candidates(configuredPath, baseDirectory, fileName))
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            try
            {
                var full = Path.GetFullPath(candidate);
                if (seen.Add(full))
                {
                    result.Add(full);
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return result;
    }

    /// <summary>
    /// 解析出一个**真的能跑起来**的适配器路径：必要时先把适配器镜像到纯 ASCII 目录。
    /// <para>
    /// netcoredbg 内部按窄字符处理自身路径，只要它的安装目录含非 ASCII 字符（例如
    /// <c>G:\学习demo\...\netcoredbg</c>），启动握手就会失败并在 5 秒后报
    /// <c>Failed command 'configurationDone' : 0x80004005</c>，且不打印任何原因。
    /// 实测对照：同一份二进制放在 <c>C:\nctmp\ntc</c> 下 1 秒内正常命中断点，
    /// 放在中文目录下必然失败，因此启动前必须换到 ASCII 路径，而不是把错误丢给用户。
    /// </para>
    /// </summary>
    /// <param name="configuredPath">显式配置路径（文件或目录）。</param>
    /// <param name="baseDirectory">程序根目录；测试可注入。</param>
    /// <param name="relocationRoot">镜像根目录；测试可注入，默认按 <see cref="ChooseRelocationRoot"/> 选。</param>
    /// <exception cref="DebugSessionException">适配器位于非 ASCII 目录且无法镜像到 ASCII 目录。</exception>
    public static string? ResolveRunnable(
        string? configuredPath = null,
        string? baseDirectory = null,
        string? relocationRoot = null)
    {
        var adapter = Resolve(configuredPath, baseDirectory);
        if (adapter is null)
        {
            return null;
        }

        return NeedsRelocation(adapter) ? Relocate(adapter, relocationRoot) : adapter;
    }

    /// <summary>路径里是否含非 ASCII 字符；这类路径会让 netcoredbg 静默失败。</summary>
    public static bool NeedsRelocation(string path)
    {
        foreach (var character in path)
        {
            if (character > 127)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 把适配器整目录镜像到 ASCII 目录并按源目录哈希分桶（同一份安装只复制一次）。
    /// 目标目录已存在就直接复用，避免多个调试会话同时复制。
    /// </summary>
    private static string Relocate(string adapterPath, string? relocationRoot)
    {
        var sourceDirectory = Path.GetDirectoryName(adapterPath)
            ?? throw new DebugSessionException(DebugMessages.AdapterRelocationFailed(adapterPath, "无法推断适配器目录"))
            {
                Code = DebugErrorCodes.AdapterStartFailed,
            };
        var fileName = Path.GetFileName(adapterPath);
        var root = relocationRoot ?? ChooseRelocationRoot();

        if (relocationRoot is not null)
        {
            // 测试注入的根目录由调用方负责，但仍要保证最终路径是 ASCII，否则等于没修。
            try
            {
                Directory.CreateDirectory(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new DebugSessionException(
                    DebugMessages.AdapterRelocationFailed(sourceDirectory, ex.Message),
                    ex)
                {
                    Code = DebugErrorCodes.AdapterStartFailed,
                };
            }
        }

        var target = Path.Combine(root, HashDirectory(sourceDirectory));
        var targetAdapter = Path.Combine(target, fileName);
        if (File.Exists(targetAdapter))
        {
            return targetAdapter;
        }

        var staging = $"{target}.staging-{Guid.NewGuid():N}";
        try
        {
            CopyDirectory(sourceDirectory, staging);
            Directory.Move(staging, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteDirectory(staging);
            if (!File.Exists(targetAdapter))
            {
                throw new DebugSessionException(
                    DebugMessages.AdapterRelocationFailed(sourceDirectory, ex.Message),
                    ex)
                {
                    Code = DebugErrorCodes.AdapterStartFailed,
                };
            }

            // 另一个会话刚好复制完成：用它的结果。
        }

        return targetAdapter;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>源目录 → 稳定短哈希。路径不分大小写，先归一化再算，避免同一目录复制两份。</summary>
    private static string HashDirectory(string sourceDirectory)
    {
        var normalized = sourceDirectory.Replace('\\', '/').ToUpperInvariant();
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexStringLower(bytes.AsSpan(0, 8));
    }

    /// <summary>
    /// 挑一个**本身也是纯 ASCII** 的可写目录：中文用户名会让
    /// <c>%LOCALAPPDATA%</c> 也带中文，直接用它等于原地打转。
    /// </summary>
    private static string ChooseRelocationRoot()
    {
        var candidates = new List<string>
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinqCode", "netcoredbg"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "LinqCode", "netcoredbg"),
            // 改名前的镜像目录保留为回退，避免已装好的 netcoredbg 被再复制一份。
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lp", "netcoredbg"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Lp", "netcoredbg"),
            Path.Combine(Path.GetTempPath(), "linqcode-netcoredbg"),
        };

        var tried = new List<string>();
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate) || NeedsRelocation(candidate))
            {
                tried.Add(candidate);
                continue;
            }

            try
            {
                Directory.CreateDirectory(candidate);
                return candidate;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                tried.Add(candidate);
            }
        }

        throw new DebugSessionException(
            DebugMessages.AdapterRelocationFailed(string.Join("; ", tried), "没有可用的纯 ASCII 可写目录"))
        {
            Code = DebugErrorCodes.AdapterStartFailed,
        };
    }

    /// <summary>在扩展根目录（如 <c>%USERPROFILE%\.trae\extensions</c>）里查找 C# 扩展携带的 netcoredbg。</summary>
    internal static IEnumerable<string> FindInExtensionRoot(string extensionsRoot, string fileName)
    {
        string[] directories;
        try
        {
            directories = Directory.GetDirectories(extensionsRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            yield break;
        }

        Array.Sort(directories, CompareExtensions);
        foreach (var directory in directories)
        {
            var candidate = Path.Combine(directory, ".debugger", "netcoredbg", fileName);
            if (File.Exists(candidate))
            {
                yield return candidate;
            }
        }
    }

    private static string AdapterFileName =>
        OperatingSystem.IsWindows() ? "netcoredbg.exe" : "netcoredbg";

    private static IEnumerable<string> Candidates(string? configuredPath, string? baseDirectory, string fileName)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            yield return configuredPath;
        }

        yield return Environment.GetEnvironmentVariable(EnvironmentVariable) ?? string.Empty;

        var root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        yield return Path.Combine(root, PackagedDirectoryName, fileName);
        yield return Path.Combine(root, fileName);

        foreach (var candidate in ExtensionCandidates(fileName))
        {
            yield return candidate;
        }

        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            yield return Path.Combine(directory.Trim(), fileName);
        }
    }

    private static IEnumerable<string> ExtensionCandidates(string fileName)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home))
        {
            yield break;
        }

        foreach (var host in ExtensionHosts)
        {
            var root = Path.Combine(home, host, "extensions");
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var candidate in FindInExtensionRoot(root, fileName))
            {
                yield return candidate;
            }
        }
    }

    private static int CompareExtensions(string left, string right)
    {
        var leftName = Path.GetFileName(left);
        var rightName = Path.GetFileName(right);
        var leftCSharp = leftName.Contains("csharp", StringComparison.OrdinalIgnoreCase);
        var rightCSharp = rightName.Contains("csharp", StringComparison.OrdinalIgnoreCase);
        if (leftCSharp != rightCSharp)
        {
            return leftCSharp ? -1 : 1;
        }

        return string.CompareOrdinal(rightName, leftName);
    }
}
