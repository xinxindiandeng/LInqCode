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
