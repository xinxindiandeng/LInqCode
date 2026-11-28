using System.IO.Compression;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

/// <summary>
/// 把安装包解压到 <c>versions/&lt;ver&gt;</c> 并切换 <c>current.txt</c> 指针。
/// </summary>
/// <remarks>
/// 只做「暂存 + 指针切换」，不替换正在运行的程序：启动时由
/// <see cref="UpdateStartupGuard"/> 拉起暂存版本，连续失败再按 <c>previous.txt</c> 回退。
/// 因此这里必须保证 <c>previous.txt</c> 写的是「切换前的当前版本」，首次更新用运行版本兜底。
/// <para>
/// 解压逐个条目做路径校验（zip-slip）：<c>ExtractToDirectory</c> 在较新运行时已防护，
/// 但这里还要先解到 staging 再整体 Move，手工解压更直白也更可控。
/// </para>
/// </remarks>
public static class UpdateInstaller
{
    /// <summary>当前版本指针文件。</summary>
    public const string CurrentPointer = "current.txt";

    /// <summary>回滚用的上一版本指针。</summary>
    public const string PreviousPointer = "previous.txt";

    /// <summary>解压安装包并切换指针，返回版本目录的完整路径。</summary>
    /// <param name="packagePath">已校验哈希的 zip。</param>
    /// <param name="version">清单版本号（同时作为目录名）。</param>
    /// <param name="installRoot">更新根目录。</param>
    /// <param name="previousVersion">当前正在运行的版本；首次更新没有 <c>current.txt</c> 时用它写 <c>previous.txt</c>，保证回滚有目标。</param>
    /// <param name="configSourceDirectory">程序目录；存在 <c>updates.json</c> 时复制进新版本，升级后仍能继续检查更新。</param>
    public static string Install(
        string packagePath,
        string version,
        string installRoot,
        string? previousVersion = null,
        string? configSourceDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        ArgumentException.ThrowIfNullOrWhiteSpace(installRoot);

        if (!UpdateVersion.TryParse(version, out _))
        {
            throw new ArgumentException($"版本号不是合法 SemVer：{version}", nameof(version));
        }

        if (!File.Exists(packagePath))
        {
            throw new FileNotFoundException("安装包不存在。", packagePath);
        }

        var root = Path.GetFullPath(installRoot);
        Directory.CreateDirectory(root);

        var staging = Path.Combine(root, ".staging", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            ExtractZip(packagePath, staging);

            var versionDirectory = Path.Combine(root, "versions", version);
            var previous = ReadPointer(root, CurrentPointer);
            if (string.IsNullOrWhiteSpace(previous))
            {
                previous = previousVersion;
            }

            if (Directory.Exists(versionDirectory))
            {
                // 同版本重装：旧目录不能直接删（可能有文件仍被占用），先挪进回收区。
                var trash = Path.Combine(root, "trash", $"{version}-{DateTime.UtcNow:yyyyMMddHHmmssfff}");
                Directory.CreateDirectory(Path.GetDirectoryName(trash)!);
                Directory.Move(versionDirectory, trash);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(versionDirectory)!);
            Directory.Move(staging, versionDirectory);
            CopyConfig(configSourceDirectory, versionDirectory);

            if (!string.IsNullOrWhiteSpace(previous) && !string.Equals(previous, version, StringComparison.OrdinalIgnoreCase))
            {
                AtomicFile.WriteAllText(Path.Combine(root, PreviousPointer), previous);
            }

            AtomicFile.WriteAllText(Path.Combine(root, CurrentPointer), version);
            return versionDirectory;
        }
        finally
        {
            TryDeleteDirectory(staging);
        }
    }

    /// <summary>把程序目录的 <c>updates.json</c> 带进新版本目录；缺失时什么也不做。</summary>
    private static void CopyConfig(string? sourceDirectory, string versionDirectory)
    {
        if (string.IsNullOrWhiteSpace(sourceDirectory))
        {
            return;
        }

        var source = Path.Combine(Path.GetFullPath(sourceDirectory), "updates.json");
        if (!File.Exists(source))
        {
            return;
        }

        try
        {
            File.Copy(source, Path.Combine(versionDirectory, "updates.json"), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 配置没带过去，新版本会回落到内置 GitHub 更新源，不该让升级失败。
        }
    }

    /// <summary>读指针；不存在或为空返回 null。</summary>
    public static string? ReadPointer(string installRoot, string fileName)
    {
        var path = Path.Combine(Path.GetFullPath(installRoot), fileName);
        if (!File.Exists(path))
        {
            return null;
        }

        var text = File.ReadAllText(path).Trim();
        return text.Length == 0 ? null : text;
    }

    private static void ExtractZip(string packagePath, string destination)
    {
        var root = Path.GetFullPath(destination);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(packagePath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) && entry.FullName.EndsWith('/'))
            {
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"安装包条目越出目标目录：{entry.FullName}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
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
            // staging 残留不影响正确性：名字带 GUID，下次不会命中。
        }
    }
}
