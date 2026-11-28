using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore;

/// <summary>
/// 随应用提供的 SQLite 示例库：首次使用时创建并写入少量种子数据，
/// 供示例脚本与集成测试有一个开箱可查的默认数据库。
/// </summary>
public static class SampleDatabase
{
    public const string FileName = "sample.db";

    public const string ConnectionName = "示例数据库";

    /// <summary>确保 <paramref name="directory"/> 下存在示例库，返回它的完整路径。</summary>
    /// <remarks>
    /// ponytail: 幂等判断只看文件是否存在；进程在写入中途被杀死会留下半成品库，
    /// 升级路径是打开后校验 <c>People</c> 表存在，不存在则删除重建。
    /// </remarks>
    public static string EnsureCreated(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName);
        if (File.Exists(path))
        {
            return path;
        }

        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            create table People (
                Id integer primary key,
                Name text not null,
                Age integer not null);

            create table Orders (
                Id integer primary key,
                PersonId integer not null references People (Id),
                Amount real not null,
                OrderedAt text not null);

            insert into People (Id, Name, Age) values
                (1, 'Ada', 36),
                (2, 'Grace', 85),
                (3, 'Alan', 41);

            insert into Orders (Id, PersonId, Amount, OrderedAt) values
                (1, 1, 12.5, '2024-01-05'),
                (2, 1, 30.0, '2024-02-11'),
                (3, 2, 99.9, '2024-03-02');
            """;
        command.ExecuteNonQuery();
        return path;
    }
}