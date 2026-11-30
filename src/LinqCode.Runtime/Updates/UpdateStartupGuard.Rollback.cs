using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

public static partial class UpdateStartupGuard
{
    // 回滚：删/挪失败的版本目录、留一张给用户看的提示条、必要时把目录送进回收站。
    /// <summary>
    /// 把当前指针退回上一版本（上一版本目录不可用时清空指针），并写下回滚提示。
    /// </summary>
    /// <param name="installRoot">更新根目录。</param>
    /// <param name="failedVersion">启动失败的版本。</param>
    /// <param name="deleteDirectory">是否把失败版本目录移入 <c>trash/</c>。</param>
    public static void Rollback(string installRoot, string failedVersion, bool deleteDirectory = true)
    {
        var root = Path.GetFullPath(installRoot);
        var previous = UpdateInstaller.ReadPointer(root, UpdateInstaller.PreviousPointer);
        var previousDirectory = string.IsNullOrWhiteSpace(previous) ? null : Path.Combine(root, "versions", previous);
        var canFallBack = previousDirectory is not null
            && !string.Equals(previous, failedVersion, StringComparison.OrdinalIgnoreCase)
            && FindExecutable(previousDirectory) is not null;

        if (canFallBack)
        {
            AtomicFile.WriteAllText(Path.Combine(root, UpdateInstaller.CurrentPointer), previous!);
            // 只回滚一级：清掉 previous，避免两个坏版本把指针来回弹。
            TryDelete(Path.Combine(root, UpdateInstaller.PreviousPointer));
        }
        else
        {
            TryDelete(Path.Combine(root, UpdateInstaller.CurrentPointer));
        }

        if (deleteDirectory)
        {
            MoveToTrash(Path.Combine(root, "versions", failedVersion), root, failedVersion);
        }

        AtomicFile.WriteAllText(Path.Combine(root, NoticeFileName), failedVersion);
    }

    /// <summary>读取并清除回滚提示；没有提示返回 null。</summary>
    public static string? ConsumeRollbackNotice(string installRoot)
    {
        var path = Path.Combine(Path.GetFullPath(installRoot), NoticeFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        var text = File.ReadAllText(path).Trim();
        TryDelete(path);
        return text.Length == 0 ? null : text;
    }

    private static void MoveToTrash(string versionDirectory, string root, string version)
    {
        if (!Directory.Exists(versionDirectory))
        {
            return;
        }

        try
        {
            var trash = Path.Combine(root, "trash", $"{version}-{DateTime.UtcNow:yyyyMMddHHmmssfff}");
            Directory.CreateDirectory(Path.GetDirectoryName(trash)!);
            Directory.Move(versionDirectory, trash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录仍被执行中的子进程占用时不强删：指针已回退，残留目录不影响正确性。
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败不影响判定。
        }
    }
}
