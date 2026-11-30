using System.Data.Common;
using System.IO;

namespace LinqCode.Abstractions.Connections;

/// <summary>连接「默认名称」的推导：取数据库名，取不到就返回 <c>null</c>。</summary>
/// <remarks>
/// 两个前端都要回答同一个问题（右键「复位名称」、右键「复制数据库名称」），
/// 所以判定放在抽象层，WPF 与 Avalonia 共用这一份，避免哪天一边取文件名、一边取连接串。
/// </remarks>
public static class ConnectionNaming
{
    /// <summary>
    /// 从连接串推断一个适合显示/复制的数据库名；推断不出来（连接串为空或语法错误）返回 <c>null</c>，
    /// 由界面决定退回当前连接名还是提示「无法推断」。
    /// </summary>
    public static string? Suggest(IConnectionInfo? info)
    {
        if (info is null)
        {
            return null;
        }

        // SQLite 的「数据库名」就是文件名，和 LINQPad 里显示的一致。
        if (ConnectionSource.SqlitePath(info) is { } path)
        {
            var fileName = FileNameWithoutExtension(path);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                return fileName;
            }
        }

        try
        {
            var builder = new DbConnectionStringBuilder();
            if (!string.IsNullOrWhiteSpace(info.ConnectionString))
            {
                builder.ConnectionString = info.ConnectionString;
            }

            // SQL Server 用 Initial Catalog，其余关系型驱动多写 Database。
            foreach (var key in new[] { "Initial Catalog", "Database" })
            {
                if (builder.TryGetValue(key, out var value) &&
                    value is string text &&
                    !string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }
        catch (ArgumentException)
        {
            // 连接串语法错误：交给驱动报，这里只表示「推断不了」。
        }

        return null;
    }

    /// <summary>按 <c>/</c> 与 <c>\</c> 两种分隔符取最后一段，再去掉扩展名。</summary>
    /// <remarks>
    /// 连接串是用户输入，可能来自另一台机器：在 Linux 上打开 Windows 写的
    /// <c>Data Source=C:\data\sales.db</c> 也要能取到 <c>sales</c>。
    /// <see cref="Path.GetFileNameWithoutExtension(string)"/> 只认当前平台的分隔符，
    /// 在 Linux 上反斜杠不是分隔符，整串都会被当成文件名返回。
    /// 这里刻意不用 <see cref="Path"/>：它判断不了「外来的」路径写法。
    /// </remarks>
    private static string? FileNameWithoutExtension(string path)
    {
        var text = path.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        var cut = text.LastIndexOfAny(['/', '\\']);
        var name = cut >= 0 ? text[(cut + 1)..] : text;

        // 前导点的隐藏文件（.gitignore）不该被剥成空串，所以要求点不在第 0 位。
        var dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }
}
