namespace LinqCode.Core.Tools;

/// <summary>本机 ILSpy 探测：只找现成安装，不下载、不捆绑。</summary>
/// <remarks>
/// WPF 与 Arc 共用这一份：找不到时前端把入口置灰并提示，而不是假装成功。
/// 探测按「PATH → 常见安装目录」的顺序，命中第一个可执行文件即可。
/// </remarks>
public static class ILSpyLocator
{
    private const string ExecutableName = "ILSpy.exe";

    private static readonly Lazy<string?> Cached = new(Probe);

    /// <summary>本机 ILSpy 可执行文件路径；未安装时为 null。</summary>
    public static string? Find() => Cached.Value;

    private static string? Probe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var path = FindInDirectories(
            ExecutableName,
            (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        if (path is not null)
        {
            return path;
        }

        foreach (var directory in KnownDirectories())
        {
            var candidate = Path.Combine(directory, ExecutableName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static IEnumerable<string> KnownDirectories()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (!string.IsNullOrEmpty(programFiles))
        {
            yield return Path.Combine(programFiles, "ILSpy");
        }

        if (!string.IsNullOrEmpty(programFilesX86))
        {
            yield return Path.Combine(programFilesX86, "ILSpy");
        }

        if (!string.IsNullOrEmpty(localAppData))
        {
            yield return Path.Combine(localAppData, "Programs", "ILSpy");
            // winget 安装的应用把启动器放在 Links 目录。
            yield return Path.Combine(localAppData, "Microsoft", "WinGet", "Links");
        }
    }

    /// <summary>在给定目录列表里找可执行文件，供测试注入目录。</summary>
    public static string? FindInDirectories(string fileName, IEnumerable<string> directories)
    {
        foreach (var directory in directories)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            try
            {
                var candidate = Path.Combine(directory.Trim(), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // PATH 里混进非法路径（含引号等）时跳过，不影响后面的目录。
            }
        }

        return null;
    }
}
