using Lp.Abstractions.Connections;
using Lp.Abstractions.Database;
using Lp.Abstractions.Schema;
using Lp.Drivers.EFCore.Database;
using Lp.Drivers.EFCore.Schema;
using Lp.Extensibility;

namespace Lp.Drivers.EFCore;

/// <summary>内置驱动注册表，App 组合根用它填充连接对话框与 Schema 树。</summary>
public static class EfCoreDrivers
{
    public static IReadOnlyList<DataContextDriver> CreateAll() =>
    [
        new SqliteDriver(),
        new SqlServerDriver(),
    ];

    public static IReadOnlyList<ISchemaProvider> CreateSchemaProviders() =>
    [
        new SqliteSchemaProvider(),
        new SqlServerSchemaProvider(),
    ];

    public static DataContextDriver? Find(string driverId) =>
        CreateAll().FirstOrDefault(driver => driver is EfCoreDriverBase ef && string.Equals(ef.DriverId, driverId, StringComparison.OrdinalIgnoreCase));

    public static IQueryConnectionFactory CreateConnectionFactory() => new EfCoreConnectionFactory();

    public static ITableDataService CreateTableDataService() => new SqliteTableService();
}
