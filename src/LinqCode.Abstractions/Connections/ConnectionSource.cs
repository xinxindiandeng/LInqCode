using System.Data.Common;
using System.IO;

namespace LinqCode.Abstractions.Connections;

/// <summary>内置驱动的 Id。驱动层与前端共用这一份，避免字面量两边各写一次。</summary>
public static class KnownDrivers
{
    public const string Sqlite = "lp.efcore.sqlite";

    public const string SqlServer = "lp.efcore.sqlserver";
}

/// <summary>
/// 连接定义里「数据源在哪」的判定：目前只对 SQLite 有意义（就是磁盘上的一个文件）。
/// </summary>
/// <remarks>
/// 放在抽象层是因为两个前端都要回答同一个问题：这条连接是不是指向一个已经被删掉的库。
/// Arc 用它给连接列表打「文件缺失」标记并批量清理；WPF 用同一份判定做同样的清理，
/// 各自实现一遍迟早会在「相对路径怎么补」这种细节上分叉。
/// </remarks>
public static class ConnectionSource
{
    /// <summary>
    /// SQLite 数据源文件的绝对路径；不是 SQLite 连接、或连接串里没有数据源时为 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 相对路径按进程当前目录补齐，与 SQLite 打开时的解析方式一致——
    /// 否则「文件存在」判断的和实际连上去的可能是两个不同的文件。
    /// </remarks>
    public static string? SqlitePath(IConnectionInfo? info)
    {
        if (info is null ||
            !string.Equals(info.DriverId, KnownDrivers.Sqlite, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            var builder = new DbConnectionStringBuilder();
            if (!string.IsNullOrWhiteSpace(info.ConnectionString))
            {
                builder.ConnectionString = info.ConnectionString;
            }

            return builder.TryGetValue("Data Source", out var value) && value is string source &&
                !string.IsNullOrWhiteSpace(source)
                ? Path.GetFullPath(source)
                : null;
        }
        catch (ArgumentException)
        {
            // 连接串语法错误：交给驱动去报，这里只表示「判不了」。
            return null;
        }
    }

    /// <summary>
    /// 指向的 SQLite 文件已经不在了。非 SQLite 一律返回 <c>false</c>：
    /// 远端连接的可达性本地判断不了，误判会让人把好连接删掉。
    /// </summary>
    public static bool IsMissing(IConnectionInfo? info) =>
        SqlitePath(info) is { } path && !File.Exists(path);
}
