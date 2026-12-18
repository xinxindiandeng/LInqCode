using LinqCode.Abstractions.Database;
using LinqCode.Drivers.EFCore.Database;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LinqCode.Drivers.EFCore.Tests;

public sealed class SqliteTableServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-table-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteTableService _service = new();
    private readonly string _connectionString;

    public SqliteTableServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _connectionString = $"Data Source={Path.Combine(_dir, "test.db")}";
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public async Task CreateDatabaseMaterializesFile()
    {
        var path = SqliteDatabase.Create(Path.Combine(_dir, "new.db"));

        Assert.True(File.Exists(path));
        Assert.True(new FileInfo(path).Length > 0);
        Assert.Empty(await _service.GetTablesAsync($"Data Source={path}"));
    }

    [Fact]
    public void CreateDatabaseRefusesExistingFile()
    {
        var path = Path.Combine(_dir, "existing.db");
        File.WriteAllText(path, "not a database");

        Assert.Throws<IOException>(() => SqliteDatabase.Create(path));
    }

    [Fact]
    public async Task CreateTableReportsColumnsAndAutoKey()
    {
        await _service.CreateTableAsync(_connectionString, new TableSchemaInfo("People",
        [
            new TableColumnInfo("Id", "INTEGER", IsPrimaryKey: true, IsAutoIncrement: true),
            new TableColumnInfo("Name", "TEXT", IsNullable: false),
            new TableColumnInfo("Age", "INTEGER"),
        ]));

        var tables = await _service.GetTablesAsync(_connectionString);
        var table = Assert.Single(tables);
        Assert.Equal("People", table.Name);
        Assert.True(table.IsEditable);
        Assert.Equal(3, table.Columns.Count);
        Assert.True(table.Columns[0].IsPrimaryKey);
        Assert.True(table.Columns[0].IsAutoIncrement);
        Assert.False(table.Columns[1].IsNullable);
    }

    [Fact]
    public async Task InsertUpdateDeleteRoundTrips()
    {
        await CreatePeopleAsync();

        await _service.InsertRowAsync(_connectionString, "People", [null, "Ada", 36]);
        var page = await _service.LoadRowsAsync(_connectionString, "People", 0, 50);
        var row = Assert.Single(page.Rows);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(new[] { "Id", "Name", "Age" }, page.Columns);
        Assert.Equal(1L, Assert.IsType<long>(row.Values[0]));
        Assert.Equal("Ada", row.Values[1]);
        Assert.Equal(36L, Assert.IsType<long>(row.Values[2]));

        await _service.UpdateRowAsync(_connectionString, "People", row.Key, [row.Values[0], "Ada L.", 37]);
        page = await _service.LoadRowsAsync(_connectionString, "People", 0, 50);
        Assert.Equal("Ada L.", page.Rows[0].Values[1]);
        Assert.Equal(37L, Assert.IsType<long>(page.Rows[0].Values[2]));

        await _service.DeleteRowAsync(_connectionString, "People", page.Rows[0].Key);
        page = await _service.LoadRowsAsync(_connectionString, "People", 0, 50);
        Assert.Empty(page.Rows);
        Assert.Equal(0, page.TotalCount);
    }

    [Fact]
    public async Task PageOffsetAndCountAreApplied()
    {
        await CreatePeopleAsync();
        for (var index = 0; index < 5; index++)
        {
            await _service.InsertRowAsync(_connectionString, "People", [null, "P" + index, index]);
        }

        var page = await _service.LoadRowsAsync(_connectionString, "People", 2, 2);

        Assert.Equal(5, page.TotalCount);
        Assert.Equal(2, page.Offset);
        Assert.Equal(2, page.Rows.Count);
        Assert.Equal("P2", page.Rows[0].Values[1]);
        Assert.Equal("P3", page.Rows[1].Values[1]);
    }

    [Fact]
    public async Task PagesStayOrderedByRowIdAfterUpdates()
    {
        await CreatePeopleAsync();
        for (var index = 0; index < 4; index++)
        {
            await _service.InsertRowAsync(_connectionString, "People", [null, "P" + index, index]);
        }

        await using (var connection = new SqliteConnection(_connectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE People SET Name = 'revised' WHERE Name = 'P1'";
            await command.ExecuteNonQueryAsync();
        }

        var first = await _service.LoadRowsAsync(_connectionString, "People", 0, 2);
        var second = await _service.LoadRowsAsync(_connectionString, "People", 2, 2);

        Assert.Equal(new[] { "P0", "revised" }, first.Rows.Select(row => row.Values[1]));
        Assert.Equal(new[] { "P2", "P3" }, second.Rows.Select(row => row.Values[1]));
    }

    [Fact]
    public async Task WithoutRowIdPagesAreOrderedByPrimaryKey()
    {
        await using (var connection = new SqliteConnection(_connectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE Words (Key TEXT PRIMARY KEY, Value TEXT) WITHOUT ROWID;" +
                "INSERT INTO Words VALUES ('c', '3'), ('a', '1'), ('d', '4'), ('b', '2');";
            await command.ExecuteNonQueryAsync();
        }

        var table = await _service.GetTableAsync(_connectionString, "Words");
        var page = await _service.LoadRowsAsync(_connectionString, "Words", 1, 2);

        Assert.True(table.IsEditable);
        Assert.Equal(new[] { "b", "c" }, page.Rows.Select(row => row.Values[0]));
    }

    [Fact]
    public async Task RenameAndDropTable()
    {
        await CreatePeopleAsync();

        await _service.RenameTableAsync(_connectionString, "People", "Users");
        Assert.Equal("Users", Assert.Single(await _service.GetTablesAsync(_connectionString)).Name);

        await _service.DropTableAsync(_connectionString, "Users");
        Assert.Empty(await _service.GetTablesAsync(_connectionString));
    }

    [Fact]
    public async Task CompositePrimaryKeyTableIsReadOnlyWhenWithoutRowid()
    {
        await using (var connection = new SqliteConnection(_connectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE Tags (Owner text not null, Name text not null, primary key (Owner, Name)) WITHOUT ROWID";
            await command.ExecuteNonQueryAsync();
        }

        var table = await _service.GetTableAsync(_connectionString, "Tags");

        Assert.False(table.IsEditable);
        var page = await _service.LoadRowsAsync(_connectionString, "Tags", 0, 10);
        Assert.NotNull(page);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.DeleteRowAsync(_connectionString, "Tags", "x"));
    }

    [Fact]
    public async Task InsertIntoAutoKeyOnlyTableUsesDefaultValues()
    {
        await _service.CreateTableAsync(_connectionString, new TableSchemaInfo("Solo",
        [
            new TableColumnInfo("Id", "INTEGER", IsPrimaryKey: true, IsAutoIncrement: true),
        ]));

        await _service.InsertRowAsync(_connectionString, "Solo", [null]);

        var page = await _service.LoadRowsAsync(_connectionString, "Solo", 0, 10);
        var row = Assert.Single(page.Rows);
        Assert.Equal(1L, Assert.IsType<long>(row.Values[0]));
    }

    [Fact]
    public async Task RequiredColumnRejectsBlankNumericValue()
    {
        await _service.CreateTableAsync(_connectionString, new TableSchemaInfo("Numbers",
        [
            new TableColumnInfo("Id", "INTEGER", IsPrimaryKey: true, IsAutoIncrement: true),
            new TableColumnInfo("Value", "INTEGER", IsNullable: false),
        ]));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.InsertRowAsync(_connectionString, "Numbers", [null, ""]));
    }

    [Fact]
    public async Task InvalidColumnTypeIsRejected()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.CreateTableAsync(_connectionString, new TableSchemaInfo("Bad",
            [
                new TableColumnInfo("Id", "INTEGER); DROP TABLE x; --"),
            ])));
    }

    private Task CreatePeopleAsync() =>
        _service.CreateTableAsync(_connectionString, new TableSchemaInfo("People",
        [
            new TableColumnInfo("Id", "INTEGER", IsPrimaryKey: true, IsAutoIncrement: true),
            new TableColumnInfo("Name", "TEXT", IsNullable: false),
            new TableColumnInfo("Age", "INTEGER"),
        ]));
}