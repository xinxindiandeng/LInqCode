using LinqCode.Abstractions.Connections;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>连接数据源判定：「这个库还在不在」两个前端共用同一份实现。</summary>
public sealed class ConnectionSourceTests
{
    [Fact]
    public void SqlitePathIsMadeAbsolute()
    {
        var info = new ConnectionInfo
        {
            DriverId = KnownDrivers.Sqlite,
            ConnectionString = "Data Source=relative.db",
        };

        var path = ConnectionSource.SqlitePath(info);

        Assert.NotNull(path);
        Assert.True(Path.IsPathRooted(path));
        Assert.EndsWith("relative.db", path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NonSqliteDriverHasNoLocalPath()
    {
        var info = new ConnectionInfo
        {
            DriverId = KnownDrivers.SqlServer,
            ConnectionString = "Server=.;Database=Lp;Integrated Security=true",
        };

        Assert.Null(ConnectionSource.SqlitePath(info));
        // 远端连接一律不算「失效」：本地判断不了可达性，误判会让人删掉好连接。
        Assert.False(ConnectionSource.IsMissing(info));
    }

    [Fact]
    public void IsMissingTracksFileOnDisk()
    {
        var directory = Path.Combine(Path.GetTempPath(), "lp-conn-source-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var existing = Path.Combine(directory, "present.db");
            File.WriteAllText(existing, string.Empty);

            var present = new ConnectionInfo
            {
                DriverId = KnownDrivers.Sqlite,
                ConnectionString = $"Data Source={existing}",
            };
            Assert.False(ConnectionSource.IsMissing(present));

            var gone = new ConnectionInfo
            {
                DriverId = KnownDrivers.Sqlite,
                ConnectionString = $"Data Source={Path.Combine(directory, "gone.db")}",
            };
            Assert.True(ConnectionSource.IsMissing(gone));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void MalformedConnectionStringIsNotTreatedAsMissing()
    {
        // 半截连接串（引号没闭合）会让 DbConnectionStringBuilder 抛 ArgumentException。
        // 那是「判不了」，不是「文件没了」——不能因此把连接标成失效。
        var info = new ConnectionInfo
        {
            DriverId = KnownDrivers.Sqlite,
            ConnectionString = "Data Source=\"unterminated",
        };

        Assert.Null(ConnectionSource.SqlitePath(info));
        Assert.False(ConnectionSource.IsMissing(info));
    }
}
