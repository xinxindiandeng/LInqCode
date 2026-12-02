using LINQPad;
using System.Data.Common;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class SqlExecutionTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(
        Path.GetTempPath(),
        "lp-sql-" + Guid.NewGuid().ToString("N") + ".db");

    public SqlExecutionTests()
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            create table People (Id integer primary key, Name text not null, Age integer not null);
            insert into People (Id, Name, Age) values (1, 'Ada', 36), (2, 'Grace', 85), (3, 'Alan', 41);
            """;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task SqlQueryEmitsGridPayload()
    {
        var sink = new CollectingSink();
        var runner = new SqlQueryRunner(new SqliteFactory(), new FormatOptions());

        var summary = await runner.ExecuteAsync(
            "sql",
            "select Id, Name from People order by Id",
            Connection(),
            sink,
            CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        var chunk = Assert.Single(sink.Chunks, c => c.Kind == ResultPayloadKind.Grid);
        var grid = Assert.IsType<GridPayload>(chunk.Grid);
        Assert.Equal(new[] { "Id", "Name" }, grid.Columns);
        Assert.Equal(3, grid.Rows.Count);
        Assert.Equal(new[] { "1", "Ada" }, grid.Rows[0]);
        Assert.Equal(3, grid.TotalRows);
        Assert.Contains("Id\tName", chunk.Text, StringComparison.Ordinal);
        Assert.Contains("<table", chunk.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GraphicalFormatSkipsTextAndHtmlCopies()
    {
        var sink = new CollectingSink();
        var runner = new SqlQueryRunner(
            new SqliteFactory(),
            new FormatOptions { EmitPlainText = false, EmitGridHtml = false });

        var summary = await runner.ExecuteAsync(
            "sql",
            "select Id, Name from People order by Id",
            Connection(),
            sink,
            CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        var chunk = Assert.Single(sink.Chunks, c => c.Kind == ResultPayloadKind.Grid);
        // 图形界面只用 Grid 渲染，另外两份副本不该白算。
        Assert.NotNull(chunk.Grid);
        Assert.Null(chunk.Text);
        Assert.Null(chunk.Html);
    }

    [Fact]
    public async Task MultipleResultSetsProduceOneGridPerSet()
    {
        var sink = new CollectingSink();
        var runner = new SqlQueryRunner(new SqliteFactory());

        var summary = await runner.ExecuteAsync(
            "sql",
            "select 1 as A; select 2 as B, 3 as C;",
            Connection(),
            sink,
            CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        var grids = sink.Chunks.Where(c => c.Kind == ResultPayloadKind.Grid).ToArray();
        Assert.Equal(2, grids.Length);
        Assert.Equal(new[] { "A" }, grids[0].Grid!.Columns);
        Assert.Equal(new[] { "B", "C" }, grids[1].Grid!.Columns);
    }

    [Fact]
    public async Task MaxRowsTruncatesAndMarksOutput()
    {
        var sink = new CollectingSink();
        var runner = new SqlQueryRunner(new SqliteFactory(), new FormatOptions { MaxRows = 2 });

        var summary = await runner.ExecuteAsync(
            "sql",
            "select Id from People order by Id",
            Connection(),
            sink,
            CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        var chunk = Assert.Single(sink.Chunks, c => c.Kind == ResultPayloadKind.Grid);
        Assert.Equal(2, chunk.Grid!.Rows.Count);
        Assert.Null(chunk.Grid.TotalRows);
        Assert.Contains("(truncated)", chunk.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidSqlBecomesRedactedErrorChunk()
    {
        var sink = new CollectingSink();
        var runner = new SqlQueryRunner(new SqliteFactory());

        var summary = await runner.ExecuteAsync("sql", "select * from Missing", Connection(), sink, CancellationToken.None);

        Assert.Equal(QueryStatus.Failed, summary.Status);
        var chunk = Assert.Single(sink.Chunks, c => c.Kind == ResultPayloadKind.Error);
        Assert.Equal("DB.QUERY_FAILED", chunk.Error!.Code);
        Assert.DoesNotContain("Password=", chunk.Error.Details, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DatabaseOpenIsAvailableInsideCSharpQuery()
    {
        const string code = """
            using var db = Database.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "select 42";
            cmd.ExecuteScalar().Dump("scalar");
            """;

        var document = QueryDocument.Parse(code);
        var compiled = await new RoslynQueryCompiler(
                cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")))
            .CompileAsync(document, new CompileOptions { QueryDirectory = Path.GetTempPath() }, CancellationToken.None);

        Assert.True(compiled.IsSuccess, string.Join(Environment.NewLine, compiled.Diagnostics.Select(d => d.Message)));

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(
            new ExecutionOptions { UseProcessIsolation = false },
            connectionFactory: new SqliteFactory());
        await session.StartAsync(CancellationToken.None);

        var summary = await session.ExecuteAsync(
            "csharp",
            compiled.Query!,
            sink,
            CancellationToken.None,
            Connection());

        Assert.Equal(QueryStatus.Completed, summary.Status);
        Assert.Contains(sink.Chunks, chunk => chunk.Text?.Contains("42", StringComparison.Ordinal) == true);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_databasePath);
        }
        catch (IOException)
        {
        }
    }

    private QueryConnection Connection() => new()
    {
        Name = "sample",
        DriverId = SqliteDriverId,
        ConnectionString = $"Data Source={_databasePath}",
    };

    private const string SqliteDriverId = "sqlite";

    private sealed class SqliteFactory : IQueryConnectionFactory
    {
        public DbConnection Create(QueryConnection connection) => new SqliteConnection(connection.ConnectionString);
    }

    private sealed class CollectingSink : IResultSink
    {
        public List<ResultChunk> Chunks { get; } = [];

        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken)
        {
            Chunks.Add(chunk);
            return Task.CompletedTask;
        }

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
