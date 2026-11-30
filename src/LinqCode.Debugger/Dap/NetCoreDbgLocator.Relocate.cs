using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public static partial class NetCoreDbgLocator
{
    // 镜像：非 ASCII 路径下把适配器整目录复制到安全根。目录哈希决定复用还是重拷，改动要一起看。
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
}
