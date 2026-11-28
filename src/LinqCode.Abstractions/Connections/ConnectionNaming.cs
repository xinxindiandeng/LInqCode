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
            var fileName = Path.GetFileNameWithoutExtension(path);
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
}
