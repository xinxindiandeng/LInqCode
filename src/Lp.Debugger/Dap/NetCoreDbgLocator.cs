namespace Lp.Debugger.Dap;

/// <summary>解析 netcoredbg 位置：显式配置 → 环境变量 → 随包目录 → 编辑器扩展目录 → PATH。</summary>
public static class NetCoreDbgLocator
{
    public const string EnvironmentVariable = "LP_NETCOREDBG_PATH";

    public const string MissingAdapterMessage =
        "未找到 netcoredbg 调试适配器。请将 netcoredbg 解压到程序目录的 netcoredbg 子目录（保留 LICENSE 与 dbgshim.dll），"
        + "或设置环境变量 LP_NETCOREDBG_PATH 指向 netcoredbg 可执行文件；"
        + "也会自动尝试 VS Code / Trae / Cursor 等编辑器扩展内置的 netcoredbg。";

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

    public static string? Resolve(string? configuredPath = null)
    {
        var fileName = OperatingSystem.IsWindows() ? "netcoredbg.exe" : "netcoredbg";
        foreach (var candidate in Candidates(configuredPath, fileName))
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

    private static IEnumerable<string> Candidates(string? configuredPath, string fileName)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            yield return configuredPath;
        }

        yield return Environment.GetEnvironmentVariable(EnvironmentVariable) ?? string.Empty;
        yield return Path.Combine(AppContext.BaseDirectory, "netcoredbg", fileName);
        yield return Path.Combine(AppContext.BaseDirectory, fileName);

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
