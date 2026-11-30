using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

/// <summary>解析 netcoredbg 位置：显式配置 → 环境变量 → 随包目录 → 编辑器扩展目录 → PATH。</summary>
public static partial class NetCoreDbgLocator
{
    public const string EnvironmentVariable = NetCoreDbgLocatorEnvironment.PathVariable;

    /// <summary>
    /// 设成文件路径后，适配器会以 <c>--log=&lt;路径&gt;</c> 启动，把它自己的时序写下来。
    /// 适配器握手失败（0x80004005）时 DAP 只回一句错误码，只有这个文件能说清它卡在哪一步。
    /// </summary>
    public const string LogEnvironmentVariable = NetCoreDbgLocatorEnvironment.LogVariable;

    /// <summary>随包目录名（相对程序根目录）。发布包与构建输出都按这个布局复制。</summary>
    public const string PackagedDirectoryName = "netcoredbg";

    /// <summary>缺失时的可操作提示。文案只有一份，两个前端与适配器共用。</summary>
    public static string MissingAdapterMessage => DebugMessages.NetCoreDbgMissing;

    /// <summary>适配器可执行文件名：Windows 是 <c>netcoredbg.exe</c>，其余平台没有扩展名。</summary>
    public static string AdapterFileName => NetCoreDbgArtifact.Current.AdapterFileName;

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

    /// <summary>
    /// 非 Windows 上额外的常见安装位置。Windows 有 PATH 与 Program Files 兜底，
    /// Linux/macOS 的用户级安装（Homebrew、dotnet tools）常不在 PATH 里（GUI 进程不读登录 shell 的配置）。
    /// </summary>
    private static readonly string[] UnixBinDirectories =
    [
        "/usr/local/bin",
        "/opt/homebrew/bin",
        "/usr/bin",
        "/opt/local/bin",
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
        // 去重口径跟文件系统一致：Windows 不区分大小写，Linux 区分（/opt/X 与 /opt/x 是两份）。
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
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
}
