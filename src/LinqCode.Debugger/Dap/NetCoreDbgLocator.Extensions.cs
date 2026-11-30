using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public static partial class NetCoreDbgLocator
{
    // VS Code 扩展里的适配器：目录布局（平台/架构子目录）与版本排序。
    /// <summary>
    /// 扩展内适配器的相对位置。Windows 的 C# 扩展放在 <c>.debugger\netcoredbg</c>，
    /// Linux/macOS 的部分版本用不带点的 <c>debugger/netcoredbg</c>——两个都探，代价只是两次 File.Exists。
    /// </summary>
    private static readonly string[][] ExtensionAdapterSubdirectories =
    [
        [".debugger", "netcoredbg"],
        ["debugger", "netcoredbg"],
    ];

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
            foreach (var parts in ExtensionAdapterSubdirectories)
            {
                var candidate = Path.Combine([directory, .. parts, fileName]);
                if (File.Exists(candidate))
                {
                    yield return candidate;
                }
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
