using System.Text.Json;
using LinqCode.Cli;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Runner;
using LinqCode.Drivers.EFCore;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LinqCode.Cli.Tests;

public sealed class SampleScriptsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-samples-" + Guid.NewGuid().ToString("N"));

    public SampleScriptsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("00-hello.linq")]
    [InlineData("01-linq-basics.linq")]
    [InlineData("02-squares.linq")]
    [InlineData("03-async.linq")]
    public async Task StageSamplesRunSuccessfully(string fileName)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exit = await RunAsync(stdout, stderr, "-format=json", "-noinfo", SamplePath(fileName));

        Assert.True(exit == ExitCodes.Success, $"{fileName} 退出码 {exit}: {stderr}");
        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.NotEmpty(json.RootElement.EnumerateArray());
    }

    /// <summary>
    /// 图表示例：八张图覆盖七种图形 + 双轴，并且 JSON 里必须带上图数据本身。
    /// </summary>
    /// <remarks>
    /// 断言图形种类而不是「退出码 0」：<c>Chart()</c> 退化成一个空块时脚本照样成功退出，
    /// 只看退出码发现不了「示例里画的其实是同一张图」。
    /// </remarks>
    [Fact]
    public async Task ChartSampleDrawsEveryKindAndKeepsChartDataInJson()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exit = await RunAsync(stdout, stderr, "-format=json", "-noinfo", SamplePath("10-charts.linq"));

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        using var json = JsonDocument.Parse(stdout.ToString());
        var charts = json.RootElement.EnumerateArray()
            .Where(chunk => chunk.GetProperty("kind").GetString() == "Chart")
            .ToArray();

        Assert.Equal(8, charts.Length);
        Assert.Equal(
            ["Line", "Bar", "Pie", "Area", "Scatter", "Radar", "Funnel", "Line"],
            charts.Select(chunk => chunk.GetProperty("chart").GetProperty("kind").GetString()));

        // 图表块的 text/html 都是 null：JSON 不带 chart 字段，就等于命令行里只剩一个 kind。
        var dual = charts[^1].GetProperty("chart");
        var series = dual.GetProperty("series");
        Assert.Equal(2, series.GetArrayLength());
        Assert.Equal(0, series[0].GetProperty("axis").GetInt32());
        Assert.Equal(1, series[1].GetProperty("axis").GetInt32());
        Assert.Equal(4, series[1].GetProperty("points").GetArrayLength());
    }

    [Fact]
    public async Task CSharpDatabaseSampleReadsThroughSelectedConnection()    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exit = await RunAsync(
            stdout,
            stderr,
            "-cx=Sample",
            "-format=json",
            "-noinfo",
            SamplePath("04-database.linq"));

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        Assert.Contains("Ada", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SqliteSampleReadsSeededDatabase()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exit = await RunAsync(
            stdout,
            stderr,
            "-cx=Sample",
            "-format=json",
            "-noinfo",
            SamplePath("08-sqlite-sample.linq"));

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        Assert.Contains("Ada", stdout.ToString(), StringComparison.Ordinal);
        // 执行的 SQL 要进 SQL 面板对应的块，而不是混进结果表格。
        Assert.Contains("select Id, Name, Age from People", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("Sql", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EfCoreSampleWritesExecutedSql()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exit = await RunAsync(
            stdout,
            stderr,
            "-cx=Sample",
            "-format=json",
            "-noinfo",
            SamplePath("09-efcore-sample.linq"));

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        // EF Core 的查询命令同样要被宿主的连接包装器记录下来。
        using var json = JsonDocument.Parse(stdout.ToString());
        var sqlChunks = json.RootElement.EnumerateArray()
            .Where(chunk => chunk.GetProperty("kind").GetString() == "Sql")
            .ToArray();
        Assert.Contains(
            sqlChunks,
            chunk => chunk.GetProperty("text").GetString()?.Contains("\"People\"", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task SqlSampleProducesGridForEachResultSet()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exit = await RunAsync(
            stdout,
            stderr,
            "-cx=Sample",
            "-format=json",
            "-noinfo",
            SamplePath("05-sql.linq"));

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        using var json = JsonDocument.Parse(stdout.ToString());
        var grids = json.RootElement.EnumerateArray()
            .Where(chunk => chunk.GetProperty("kind").GetString() == "Grid")
            .ToArray();
        Assert.Equal(2, grids.Length);
        Assert.Equal("Id", grids[0].GetProperty("grid").GetProperty("columns")[0].GetString());
        Assert.Equal("Total", grids[1].GetProperty("grid").GetProperty("columns")[0].GetString());
    }

    private async Task<int> RunAsync(StringWriter stdout, StringWriter stderr, params string[] args)
    {
        var database = SampleDatabase.EnsureCreated(_dir);

        WriteConnections(database);
        using var app = new LprunApp(
            new RoslynQueryCompiler(),
            new QuerySessionFactory(connectionFactory: EfCoreDrivers.CreateConnectionFactory()),
            packageRestorer: null,
            Path.Combine(_dir, "connections.json"));

        var parsed = ArgParser.Parse(args);
        Assert.NotNull(parsed.Args);
        return await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);
    }

    private void WriteConnections(string database)
    {
        var json = $$"""
            {
              "version": 1,
              "connections": [
                {
                  "id": "{{Guid.NewGuid():D}}",
                  "name": "Sample",
                  "driverId": "lp.efcore.sqlite",
                  "connectionString": "Data Source={{database.Replace("\\", "\\\\", StringComparison.Ordinal)}}"
                }
              ]
            }
            """;
        File.WriteAllText(Path.Combine(_dir, "connections.json"), json);
    }

    private static string SamplePath(string fileName) =>
        Path.Combine(FindRepositoryRoot(), "samples", fileName);

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LinqCode.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
