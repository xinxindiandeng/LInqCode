using LinqCode.Abstractions.Connections;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>连接默认名的推导：两个前端右键「复位名称 / 复制数据库名称」共用同一份实现。</summary>
public sealed class ConnectionNamingTests
{
    [Fact]
    public void SqliteTakesFileNameWithoutExtension()
    {
        var info = new ConnectionInfo
        {
            DriverId = KnownDrivers.Sqlite,
            ConnectionString = @"Data Source=C:\data\sales.db",
        };

        Assert.Equal("sales", ConnectionNaming.Suggest(info));
    }

    [Fact]
    public void SqliteAcceptsEitherPlatformsSeparator()
    {
        // 连接串是用户输入，可能来自另一台机器：Windows 写的路径在 Linux 上也要能取到文件名，
        // 反过来同理。Path.GetFileNameWithoutExtension 只认当前平台的分隔符，
        // Linux 上拿 "C:\data\sales.db" 会把整串当文件名（CI 的 linux-x64 job 就是这么红的）。
        var windowsStyle = new ConnectionInfo
        {
            DriverId = KnownDrivers.Sqlite,
            ConnectionString = @"Data Source=C:\data\sales.db",
        };
        var unixStyle = new ConnectionInfo
        {
            DriverId = KnownDrivers.Sqlite,
            ConnectionString = "Data Source=/var/data/sales.db",
        };

        Assert.Equal("sales", ConnectionNaming.Suggest(windowsStyle));
        Assert.Equal("sales", ConnectionNaming.Suggest(unixStyle));
    }

    [Fact]
    public void SqlServerTakesInitialCatalog()
    {
        var info = new ConnectionInfo
        {
            DriverId = KnownDrivers.SqlServer,
            ConnectionString = "Server=.;Initial Catalog=Northwind;Integrated Security=true",
        };

        Assert.Equal("Northwind", ConnectionNaming.Suggest(info));
    }

    [Fact]
    public void DatabaseKeyIsAlsoAccepted()
    {
        var info = new ConnectionInfo
        {
            DriverId = "lp.efcore.postgres",
            ConnectionString = "Host=localhost;Database=shop",
        };

        Assert.Equal("shop", ConnectionNaming.Suggest(info));
    }

    [Fact]
    public void NoDerivableNameReturnsNull()
    {
        // 推断不出来时返回 null，界面据此提示或退回当前连接名，而不是把空串写成新名字。
        var info = new ConnectionInfo
        {
            DriverId = KnownDrivers.SqlServer,
            ConnectionString = "Server=.;Integrated Security=true",
        };

        Assert.Null(ConnectionNaming.Suggest(info));
        Assert.Null(ConnectionNaming.Suggest(null));
    }
}
