using System.Data.Common;
using LinqCode.Abstractions.Connections;

namespace LinqCode.Drivers.EFCore;

/// <summary>把执行快照交给具体静态驱动，避免 Runtime 直接依赖提供程序。</summary>
public sealed class EfCoreConnectionFactory : IQueryConnectionFactory
{
    public DbConnection Create(QueryConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (EfCoreDrivers.Find(connection.DriverId) is not EfCoreDriverBase driver)
        {
            throw new InvalidOperationException($"未安装驱动：{connection.DriverId}");
        }

        var info = new ConnectionInfo
        {
            Name = connection.Name,
            DriverId = connection.DriverId,
            ConnectionString = connection.ConnectionString,
            AttachFile = connection.AttachFile,
        };

        return driver.CreateConnectionForExecution(info);
    }
}
