using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public static partial class NetCoreDbgLocator
{
    // 候选路径：把配置、基目录、扩展目录三条来源摊平成一条有序候选链。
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

        if (OperatingSystem.IsWindows())
        {
            yield break;
        }

        // GUI 进程不读登录 shell 的 PATH：从桌面图标启动时 Homebrew / dotnet tools 的安装目录
        // 通常不在 PATH 里，光靠上面那段会「终端里能找到、双击找不到」。这几个是约定位置。
        foreach (var directory in UnixBinDirectories)
        {
            yield return Path.Combine(directory, fileName);
        }

        var userTools = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet", "tools");
        yield return Path.Combine(userTools, fileName);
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
}
