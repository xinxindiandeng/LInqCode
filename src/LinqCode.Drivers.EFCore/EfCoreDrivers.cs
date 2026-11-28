using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Schema;
using LinqCode.Drivers.EFCore.Database;
using LinqCode.Drivers.EFCore.Schema;
using LinqCode.Extensibility;

namespace LinqCode.Drivers.EFCore;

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
