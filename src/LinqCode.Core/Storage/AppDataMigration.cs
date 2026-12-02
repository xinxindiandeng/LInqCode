namespace LinqCode.Core.Storage;

/// <summary>
/// 品牌改名后的用户数据目录迁移：<c>%APPDATA%\Lp</c> → <c>%APPDATA%\LinqCode</c>，
/// <c>%LOCALAPPDATA%\Lp</c> → <c>%LOCALAPPDATA%\LinqCode</c>。
/// </summary>
/// <remarks>
/// 放在 Core（最低层，WPF / Arc / CLI / Host / 指令助手都引用它），各入口启动早期调用一次。
/// 幂等：目标已存在就跳过；跨卷或被占用导致移动失败时，先复制到临时目录再整体换名，
/// 避免半成品目录阻塞下次重试。<c>%TEMP%</c> 下的缓存可再生，不迁移。
/// ponytail: 只迁移这两个漫游根；ProgramData 下已安装的 netcoredbg 由定位器保留旧路径回退。
/// </remarks>
public static class AppDataMigration
{
    private const string OldFolderName = "Lp";
    private const string NewFolderName = "LinqCode";

    /// <summary>连接串修复完成标记：置位后不再每次启动全树扫描。</summary>
    private const string RepairMarkerFileName = ".connection-paths-repaired";

    private static int _started;

    /// <summary>在进程启动早期调用；重复调用只执行一次。</summary>
    public static void EnsureMigrated()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

        var roaming = TryMigrate(Environment.SpecialFolder.ApplicationData);
        var local = TryMigrate(Environment.SpecialFolder.LocalApplicationData);
        RepairStoredConnectionPaths(roaming, local);
    }

    private static string? TryMigrate(Environment.SpecialFolder folder)
    {
        var root = Environment.GetFolderPath(folder);
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        MigrateDirectory(Path.Combine(root, OldFolderName), Path.Combine(root, NewFolderName));
        return root;
    }

    /// <summary>把 <paramref name="source"/> 迁移到 <paramref name="target"/>；源不存在或目标已存在时不动。</summary>
    public static void MigrateDirectory(string source, string target)
    {
        try
        {
            if (!Directory.Exists(source) || Directory.Exists(target))
            {
                return;
            }

            try
            {
                Directory.Move(source, target);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 跨卷移动不被支持，退回复制。
            }

            var staging = target + ".migrating";
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }

            CopyDirectory(source, staging);
            Directory.Move(staging, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 迁移失败不能挡住启动：旧数据留在原处，新目录按需重建。
        }
    }

    /// <summary>
    /// 把 <c>connections.json</c> 里指向旧目录的绝对路径改到新目录。
    /// </summary>
    /// <remarks>
    /// 目录搬走之后，连接串里存的还是旧根（示例库是 <c>%APPDATA%\Lp\samples\sample.db</c>），
    /// 打开时 SQLite 报 <c>unable to open database file</c>；而目录迁移只在首次启动跑一次，
    /// 已经迁过的机器不会再来一遍。
    /// </remarks>
    /// <remarks>
    /// 全树扫描只在没有完成标记时做一次：Host 进程每次查询都会启动并调用这里，
    /// 常驻的 <c>AllDirectories</c> 枚举是纯浪费。扫描成功才写标记，失败留待下次重试。
    /// ponytail: 标记的上限是把旧机器的数据目录整份拷回来时不会自动重扫，删掉标记即可。
    /// </remarks>
    public static void RepairStoredConnectionPaths(string? roamingRoot, string? localRoot)
    {
        if (string.IsNullOrEmpty(roamingRoot))
        {
            return;
        }

        var home = Path.Combine(roamingRoot, NewFolderName);
        var marker = Path.Combine(home, RepairMarkerFileName);
        try
        {
            if (!Directory.Exists(home) || File.Exists(marker))
            {
                return;
            }

            // 不止根目录一份：Arc 的仓库在 arc\ 子目录下（示例库也走 arc\samples\sample.db）。
            // 只修根目录那份，Arc 里打开示例库照样报 error 14，所以整棵树都扫一遍。
            foreach (var path in Directory.EnumerateFiles(home, "connections.json", SearchOption.AllDirectories))
            {
                RepairConnectionFile(path, roamingRoot, localRoot);
            }

            File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 修路径失败不能挡住启动：连接仍按原样读出，只是打开库时可能失败。
        }
    }

    private static void RepairConnectionFile(string path, string roamingRoot, string? localRoot)
    {
        var text = File.ReadAllText(path);
        var repaired = text;
        foreach (var root in new[] { roamingRoot, localRoot })
        {
            if (string.IsNullOrEmpty(root))
            {
                continue;
            }

            var oldRoot = Path.Combine(root, OldFolderName);
            var newRoot = Path.Combine(root, NewFolderName);
            // JSON 里的反斜杠是转义的；老文件也可能存正斜杠，两种写法都要覆盖。
            repaired = ReplacePrefix(repaired, oldRoot, newRoot, escaped: true);
            repaired = ReplacePrefix(repaired, oldRoot, newRoot, escaped: false);
        }

        if (!string.Equals(repaired, text, StringComparison.Ordinal))
        {
            // 先写旁路临时文件再整体替换，避免进程中途退出留下半截 connections.json。
            var staging = path + ".tmp";
            File.WriteAllText(staging, repaired);
            File.Move(staging, path, overwrite: true);
        }
    }

    private static string ReplacePrefix(string text, string oldRoot, string newRoot, bool escaped)
    {
        var separator = escaped ? "\\\\" : "/";
        var oldPrefix = (escaped ? oldRoot.Replace("\\", "\\\\", StringComparison.Ordinal) : oldRoot.Replace('\\', '/')) + separator;
        var newPrefix = (escaped ? newRoot.Replace("\\", "\\\\", StringComparison.Ordinal) : newRoot.Replace('\\', '/')) + separator;
        return text.Replace(oldPrefix, newPrefix, StringComparison.OrdinalIgnoreCase);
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
}
