using System.Data.Common;
using System.Diagnostics;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Schema;
using LinqCode.Drivers.EFCore;
using LinqCode.Drivers.EFCore.Schema;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LinqCode.Drivers.EFCore.Tests;

public sealed class DriverTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-driver-" + Guid.NewGuid().ToString("N"));

    public DriverTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void BuiltinModuleDeclaresBothDriversAndStartupActivation()
    {
        var descriptor = EfCoreModule.Descriptor;

        Assert.Equal(ModuleKind.Builtin, descriptor.Kind);
        Assert.Contains(descriptor.Activation, item => item.Kind == ActivationKind.Startup);
        Assert.Contains(descriptor.Contributions, item =>
            item.Point == "dataContextDrivers" && item.Id == SqliteDriver.Id);
        Assert.Contains(descriptor.Contributions, item =>
            item.Point == "dataContextDrivers" && item.Id == SqlServerDriver.Id);
    }

    [Fact]
    public async Task SqliteConnectionAndSchemaWorkWithoutServer()
    {
        var database = Path.Combine(_dir, "demo.db");
        await CreateSqliteDatabaseAsync(database);

        var info = new ConnectionInfo
        {
            Name = "Demo",
            DriverId = SqliteDriver.Id,
            ConnectionString = $"Data Source={database}",
        };

        var driver = new SqliteDriver();
        var test = driver.TestConnectionDetailed(info);
        Assert.True(test.Success, test.Error);
        Assert.Contains("demo.db", driver.GetConnectionDescription(info), StringComparison.Ordinal);
        Assert.Contains(typeof(SqliteConnection).Assembly.Location, driver.GetAssembliesToAdd(info));

        var provider = new SqliteSchemaProvider();
        Assert.True(provider.CanHandle(info));

        var stopwatch = Stopwatch.StartNew();
        var roots = await provider.GetRootAsync(info, CancellationToken.None);
        var folders = await provider.GetChildrenAsync(info, Assert.Single(roots), CancellationToken.None);
        Assert.Equal(2, folders.Count);
        Assert.All(folders, node => Assert.Equal(SchemaNodeKind.Folder, node.Kind));

        var tablesFolder = folders.Single(node => node.Name == "表");
        var tables = await provider.GetChildrenAsync(info, tablesFolder, CancellationToken.None);
        var table = Assert.Single(tables);
        Assert.Equal("People", table.Name);
        Assert.Equal(SchemaNodeKind.Table, table.Kind);

        var columns = await provider.GetChildrenAsync(info, table, CancellationToken.None);
        stopwatch.Stop();

        Assert.Equal(["Id", "Name"], columns.Select(column => column.Name));
        Assert.Equal("INTEGER", columns[0].Detail);
        Assert.Contains("PK", columns[0].ToolTip, StringComparison.Ordinal);
        Assert.Contains("NOT NULL", columns[1].ToolTip, StringComparison.Ordinal);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(300), $"Schema 展开耗时 {stopwatch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task SqliteSchemaIncludesViews()
    {
        var database = Path.Combine(_dir, "views.db");
        await CreateSqliteDatabaseAsync(database);
        var info = new ConnectionInfo
        {
            Name = "Demo",
            DriverId = SqliteDriver.Id,
            ConnectionString = $"Data Source={database}",
        };

        var provider = new SqliteSchemaProvider();
        var root = Assert.Single(await provider.GetRootAsync(info, CancellationToken.None));
        var folders = await provider.GetChildrenAsync(info, root, CancellationToken.None);
        var viewsFolder = folders.Single(node => node.Name == "视图");
        var views = await provider.GetChildrenAsync(info, viewsFolder, CancellationToken.None);

        Assert.Equal("ActivePeople", Assert.Single(views).Name);
    }

    [Fact]
    public void SqliteTestConnectionFailsGracefullyForBadPath()
    {
        var info = new ConnectionInfo
        {
            Name = "Broken",
            DriverId = SqliteDriver.Id,
            ConnectionString = "Data Source=" + Path.Combine(_dir, "missing", "nope.db"),
        };

        var result = new SqliteDriver().TestConnectionDetailed(info);

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Null(result.MissingAssembly);
    }

    [Fact]
    public void SqlServerTestConnectionFailureHasNoPlaintextPassword()
    {
        var info = new ConnectionInfo
        {
            Name = "Sql",
            DriverId = SqlServerDriver.Id,
            ConnectionString =
                "Server=127.0.0.1,1;Database=demo;User Id=u;Password=hunter2;Connect Timeout=1;TrustServerCertificate=true",
        };

        var result = new SqlServerDriver().TestConnectionDetailed(info);

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.DoesNotContain("hunter2", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SqlServerRootIsLazyAndNeedsNoServer()
    {
        var info = new ConnectionInfo
        {
            Name = "Sql",
            DriverId = SqlServerDriver.Id,
            ConnectionString = "Server=127.0.0.1,1;Database=demo;Connect Timeout=1",
        };

        var provider = new SqlServerSchemaProvider();
        var root = Assert.Single(await provider.GetRootAsync(info, CancellationToken.None));
        var folders = await provider.GetChildrenAsync(info, root, CancellationToken.None);

        Assert.Equal(["表", "视图", "存储过程", "函数"], folders.Select(node => node.Name));
    }

    [Fact]
    public void MissingDependencyIsReportedWithoutThrowing()
    {
        var result = new BrokenDriver().TestConnectionDetailed(new ConnectionInfo
        {
            Name = "Broken",
            DriverId = "broken",
        });

        Assert.False(result.Success);
        Assert.Equal("Microsoft.Data.SqlClient", result.MissingAssembly);
        Assert.Contains("Microsoft.Data.SqlClient", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectionDescriptionOmitsPassword()
    {
        var info = new ConnectionInfo
        {
            Name = "Demo",
            DriverId = SqlServerDriver.Id,
            ConnectionString = "Server=db;Database=app;User Id=u;Password=hunter2",
        };

        var description = new SqlServerDriver().GetConnectionDescription(info);

        Assert.Contains("db", description, StringComparison.Ordinal);
        Assert.Contains("app", description, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", description, StringComparison.Ordinal);
    }

    [Fact]
    public void GridAdapterPagesCollectionsAndStreams()
    {
        var list = Enumerable.Range(0, 1000).ToList();
        var page = GridAdapter.ToPage(list, 990, 20);

        Assert.Equal(990, page.Offset);
        Assert.Equal(10, page.Rows.Count);
        Assert.Equal(1000, page.TotalCount);
        Assert.Equal(990, page.Rows[0]);

        var streamed = GridAdapter.ToPage(Produce(), 5000, 3);
        Assert.Null(streamed.TotalCount);
        Assert.Equal([5000, 5001, 5002], streamed.Rows);
    }

    [Fact]
    public void GridAdapterFirstPageOfMillionRowsIsFast()
    {
        var million = Enumerable.Range(0, 1_000_000).ToList();
        var stopwatch = Stopwatch.StartNew();

        var page = GridAdapter.ToPage(million, 0, 100);

        stopwatch.Stop();
        Assert.Equal(100, page.Rows.Count);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(300), $"首屏耗时 {stopwatch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void RegistryExposesBuiltInDriversAndProviders()
    {
        var drivers = EfCoreDrivers.CreateAll();
        var providers = EfCoreDrivers.CreateSchemaProviders();

        Assert.Equal(2, drivers.Count);
        Assert.Equal(2, providers.Count);
        Assert.NotNull(EfCoreDrivers.Find(SqliteDriver.Id));
        Assert.Null(EfCoreDrivers.Find("missing"));
    }

    private static async Task CreateSqliteDatabaseAsync(string path)
    {
        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE People (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL);
            CREATE VIEW ActivePeople AS SELECT * FROM People;
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static IEnumerable<int> Produce()
    {
        var value = 0;
        while (true)
        {
            yield return value++;
        }
    }

    private sealed class BrokenDriver : EfCoreDriverBase
    {
        public override string DriverId => "broken";

        public override string Name => "Broken";

        protected override string ProviderNamespace => "Missing";

        protected override Type ProviderConnectionType => typeof(DbConnection);

        protected override DbConnection CreateConnection(IConnectionInfo cxInfo) =>
            throw new FileNotFoundException(
                "Could not load file or assembly 'Microsoft.Data.SqlClient, Version=7.0.0.0'.",
                "Microsoft.Data.SqlClient.dll");
    }
}
