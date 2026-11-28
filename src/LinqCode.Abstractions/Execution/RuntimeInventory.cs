using System.Globalization;
using System.Runtime.InteropServices;

namespace LinqCode.Abstractions.Execution;

/// <summary>本机某一代 .NET 运行时（"8.0" 这种主次版本）及其引用包目录。</summary>
/// <param name="Version">主次版本，如 <c>8.0</c>。</param>
/// <param name="RuntimeDirectory">运行时目录（<c>shared/Microsoft.NETCore.App/8.0.x</c>）。</param>
/// <param name="ReferenceDirectory">引用包目录（<c>packs/…/ref/net8.0</c>）；本机没装引用包时为 null。</param>
public sealed record RuntimeInstallation(
    string Version,
    string RuntimeDirectory,
    string? ReferenceDirectory)
{
    public bool HasReferencePack => ReferenceDirectory is not null;
}

/// <summary>
/// 本机 .NET 安装清单：运行时目录与引用包目录的**文件级**探测。
/// </summary>
/// <remarks>
/// 【为什么不起 <c>dotnet --list-runtimes</c>】那需要 PATH 上有 dotnet CLI，还要起进程、读管道、等退出。
/// 一旦宿主被以别的方式拉起（桌面快捷方式、被上层程序 wrap、PATH 被裁剪），这一步会静默失败，
/// 表现就是工具栏的 .NET 下拉只剩 "Auto" —— 用户看到的是"本机没装 .NET"，其实装了十几个版本。
/// 目录枚举没有这些前提：<c>shared/Microsoft.NETCore.App</c> 下有什么，本机就能跑什么。
/// <para>
/// 【为什么同时给引用包】编译期用的是引用程序集（ref pack），不是运行时程序集。运行时装了 5.0
/// 但 SDK 已卸载时时，引用包不存在，选它只能回退到宿主引用——那等于选了个假版本。把"有没有引用包"
/// 暴露出来，下拉框才能如实标注，而不是等用户编译出一堆莫名其妙的错误。
/// </para>
/// </remarks>
public static class RuntimeInventory
{
    private static readonly Lazy<IReadOnlyList<RuntimeInstallation>> Cached =
        new(Scan, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>本机已安装的运行时，按版本倒序（同一主次版本取最高补丁）。</summary>
    public static IReadOnlyList<RuntimeInstallation> Runtimes => Cached.Value;

    /// <summary>按主次版本号取引用包目录（如 "8.0" → <c>…/ref/net8.0</c>）；不存在返回 null。</summary>
    public static string? FindReferenceDirectory(string? version)
    {
        if (string.IsNullOrWhiteSpace(version) || !TryParseMajorMinor(version, out var major, out var minor))
        {
            return null;
        }

        return Runtimes
            .FirstOrDefault(item =>
                string.Equals(item.Version, FormatVersion(major, minor), StringComparison.Ordinal))
            ?.ReferenceDirectory;
    }

    /// <summary>dotnet 根目录：优先 DOTNET_ROOT，其次由当前运行时目录反推，最后退到 Program Files。</summary>
    public static string DotnetRoot()
    {
        var roots = Roots();
        return roots.Count > 0 ? roots[0] : Path.Combine(ProgramFilesDirectory, "dotnet");
    }

    private static IReadOnlyList<RuntimeInstallation> Scan()
    {
        // 同一主次版本可能有多个补丁目录，只保留最高的那个（与工具栏下拉"一个版本一项"一致）。
        var best = new Dictionary<string, (Version Patch, string Directory)>(StringComparer.Ordinal);
        foreach (var root in Roots())
        {
            var shared = Path.Combine(root, "shared", "Microsoft.NETCore.App");
            if (!Directory.Exists(shared))
            {
                continue;
            }

            IEnumerable<string> directories;
            try
            {
                directories = Directory.EnumerateDirectories(shared);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var directory in directories)
            {
                if (!Version.TryParse(Path.GetFileName(directory), out var patch)
                    || !File.Exists(Path.Combine(directory, "System.Runtime.dll")))
                {
                    continue;
                }

                var key = FormatVersion(patch.Major, patch.Minor);
                if (best.TryGetValue(key, out var existing) && existing.Patch >= patch)
                {
                    continue;
                }

                best[key] = (patch, directory);
            }
        }

        var installations = new List<RuntimeInstallation>(best.Count);
        foreach (var (key, entry) in best)
        {
            installations.Add(new RuntimeInstallation(key, entry.Directory, LocateReferenceDirectory(key)));
        }

        installations.Sort((left, right) => CompareVersion(right.Version, left.Version));
        return installations;
    }

    /// <summary>在 packs 目录里找该主次版本最高的引用包，再定位真正的 ref 目标框架目录。</summary>
    private static string? LocateReferenceDirectory(string majorMinor)
    {
        if (!TryParseMajorMinor(majorMinor, out var major, out var minor))
        {
            return null;
        }

        foreach (var root in Roots())
        {
            var packRoot = Path.Combine(root, "packs", "Microsoft.NETCore.App.Ref");
            if (!Directory.Exists(packRoot))
            {
                continue;
            }

            string? bestVersionDirectory = null;
            Version? bestVersion = null;
            foreach (var directory in Directory.EnumerateDirectories(packRoot))
            {
                if (!Version.TryParse(Path.GetFileName(directory), out var version)
                    || version.Major != major
                    || version.Minor != minor)
                {
                    continue;
                }

                if (bestVersion is null || version > bestVersion)
                {
                    bestVersion = version;
                    bestVersionDirectory = directory;
                }
            }

            if (bestVersionDirectory is null)
            {
                continue;
            }

            var refRoot = Path.Combine(bestVersionDirectory, "ref");
            if (!Directory.Exists(refRoot))
            {
                continue;
            }

            // ref 下的目标框架目录名随版本变化（net8.0 / netcoreapp3.1），以 System.Runtime.dll 判定。
            var refDirectory = Directory.EnumerateDirectories(refRoot)
                .FirstOrDefault(path => File.Exists(Path.Combine(path, "System.Runtime.dll")));
            if (refDirectory is not null)
            {
                return refDirectory;
            }
        }

        return null;
    }

    private static IReadOnlyList<string> Roots()
    {
        var roots = new List<string>(3);

        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return;
            }

            var full = Path.GetFullPath(path);
            if (!roots.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                roots.Add(full);
            }
        }

        Add(Environment.GetEnvironmentVariable("DOTNET_ROOT"));

        // 当前进程自己就跑在受管运行时里：<root>/shared/Microsoft.NETCore.App/<version>/
        try
        {
            var runtimeDirectory = RuntimeEnvironment.GetRuntimeDirectory().TrimEnd(Path.DirectorySeparatorChar);
            var versionDirectory = Path.GetDirectoryName(runtimeDirectory);   // …\Microsoft.NETCore.App
            var appDirectory = versionDirectory is null ? null : Path.GetDirectoryName(versionDirectory); // …\shared
            Add(appDirectory is null ? null : Path.GetDirectoryName(appDirectory)); // <root>
        }
        catch (ArgumentException)
        {
            // 运行时目录不可解析时只靠环境变量与默认安装位置。
        }

        Add(Path.Combine(ProgramFilesDirectory, "dotnet"));
        return roots;
    }

    private static string ProgramFilesDirectory =>
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    private static string FormatVersion(int major, int minor) =>
        string.Create(CultureInfo.InvariantCulture, $"{major}.{minor}");

    private static bool TryParseMajorMinor(string? text, out int major, out int minor)
    {
        major = 0;
        minor = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var segments = text.Split('.');
        return segments.Length >= 2
               && int.TryParse(segments[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out major)
               && int.TryParse(segments[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out minor);
    }

    private static int CompareVersion(string left, string right) =>
        ParseVersion(left).CompareTo(ParseVersion(right));

    private static Version ParseVersion(string text) => Version.TryParse(text, out var version) ? version : new Version(0, 0);
}
