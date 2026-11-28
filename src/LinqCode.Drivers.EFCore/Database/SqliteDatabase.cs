using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore.Database;

/// <summary>新建 SQLite 数据库文件，交给连接仓库登记成新连接。</summary>
public static class SqliteDatabase
{
    /// <summary>在 <paramref name="path"/> 创建空库并返回完整路径；文件已存在时拒绝覆盖。</summary>
    public static string Create(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (File.Exists(fullPath))
        {
            throw new IOException($"文件已存在，请换一个名称：{fullPath}");
        }

        if (Path.GetDirectoryName(fullPath) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        var connectionString = new SqliteConnectionStringBuilder { DataSource = fullPath }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        // VACUUM 会把库头写盘，避免留下 0 字节文件让后续工具误判。
        command.CommandText = "VACUUM";
        command.ExecuteNonQuery();
        return fullPath;
    }
}