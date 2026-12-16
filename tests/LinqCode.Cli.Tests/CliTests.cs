using LINQPad;
using System.Globalization;
using System.Text.Json;
using LinqCode.Abstractions.Results;
using LinqCode.Cli;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Runner;
using LinqCode.Core.Queries;
using LinqCode.Drivers.EFCore;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LinqCode.Cli.Tests;

public sealed class CliTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-cli-" + Guid.NewGuid().ToString("N"));

    public CliTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void ParserReadsOptionsAndScriptArgs()
    {
        var result = ArgParser.Parse(
        [
            "-lang=s",
            "-cx=demo",
            "-format=json",
            "-warn",
            "-compile",
            "-nunuget",
            "-noinfo",
            "script.linq",
            "arg1",
            "-not-an-option",
        ]);

        Assert.Null(result.Error);
        Assert.False(result.ShowHelp);
        var args = Assert.IsType<CliArgs>(result.Args);
        Assert.Equal("script.linq", args.ScriptPath);
        Assert.Equal(QueryKind.Statements, args.Language);
        Assert.Equal("demo", args.ConnectionName);
        Assert.Equal(OutputFormat.Json, args.Format);
        Assert.True(args.Warn);
        Assert.True(args.CompileOnly);
        Assert.True(args.RefreshNuGet);
        Assert.True(args.NoInfo);
        Assert.Equal(["arg1", "-not-an-option"], args.ScriptArgs);
    }

    [Fact]
    public void ParserRejectsOptionsAfterScriptPath()
    {
        // 选项写在脚本之后会被当成脚本参数（Main 收到 "-cx=demo"），
        // 用户看到的是「连接没生效」而不是任何错误 —— 这比报错更难排查。
        var result = ArgParser.Parse(["script.linq", "-cx=demo"]);

        Assert.NotNull(result.Error);
        Assert.Contains("-cx=demo", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void ParserStillPassesUnknownDashArgumentsToTheScript()
    {
        // 脚本自己的参数可以长得像选项：只要不是 lprun 认识的选项就照常透传。
        var result = ArgParser.Parse(["script.linq", "-not-an-option"]);

        Assert.Null(result.Error);
        Assert.Equal(["-not-an-option"], Assert.IsType<CliArgs>(result.Args).ScriptArgs);
    }

    [Fact]
    public void ParserSupportsLanguageAliases()
    {
        Assert.True(ArgParser.TryParseLanguage("e", out var expression));
        Assert.Equal(QueryKind.Expression, expression);
        Assert.True(ArgParser.TryParseLanguage("Program", out var program));
        Assert.Equal(QueryKind.Program, program);
        Assert.False(ArgParser.TryParseLanguage("fsharp", out _));
    }

    [Fact]
    public void ParserAcceptsGnuStyleHelpFlags()
    {
        Assert.True(ArgParser.Parse(["--help"]).ShowHelp);
        Assert.True(ArgParser.Parse(["-help"]).ShowHelp);
        Assert.True(ArgParser.Parse(["-?"]).ShowHelp);
        Assert.True(ArgParser.Parse(["-h"]).ShowHelp);
    }

    [Fact]
    public void ParserRejectsUnknownFormat()
    {
        var result = ArgParser.Parse(["-format=xml", "script.linq"]);

        Assert.NotNull(result.Error);
        Assert.Contains("xml", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompileModeProducesDllAndExitsZero()
    {
        var path = WriteScript("compile.linq", "\"hello\"");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var parsed = ArgParser.Parse(["-compile", path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.True(File.Exists(Path.Combine(_dir, "query.dll")), stderr.ToString());
    }

    [Fact]
    public async Task SyntaxErrorReturnsCompileExitCodeWithLocation()
    {
        var path = WriteScript("bad.linq", "var x = ;");
        using var app = CreateApp();

        var stderr = new StringWriter();
        var parsed = ArgParser.Parse([path]);

        var exit = await app.RunAsync(parsed.Args!, new StringWriter(), stderr, CancellationToken.None);

        Assert.Equal(ExitCodes.CompileError, exit);
        var message = stderr.ToString();
        Assert.Contains("CS", message, StringComparison.Ordinal);
        Assert.Contains("(1,", message, StringComparison.Ordinal);
    }

    /// <summary>编译失败时 JSON 仍必须是完整文档（流式数组要收尾），否则机器消费方解析直接失败。</summary>
    [Fact]
    public async Task CompileFailureStillEmitsValidJson()
    {
        var path = WriteScript("badjson.linq", "var x = ;");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var parsed = ArgParser.Parse(["-format=json", path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, new StringWriter(), CancellationToken.None);

        Assert.Equal(ExitCodes.CompileError, exit);
        using var json = JsonDocument.Parse(stdout.ToString());
        Assert.Equal(JsonValueKind.Array, json.RootElement.ValueKind);
        Assert.Empty(json.RootElement.EnumerateArray());
    }

    /// <summary>
    /// <c>-lang</c> 把 Program 脚本改成语句/表达式时，<c>Main(string[] args)</c> 不会被展开成顶层语句：
    /// 旧实现编译通过、运行成功却一个字符都不输出。这种「成功但没有输出」必须变成明确报错。
    /// </summary>
    [Fact]
    public async Task LanguageOverrideOnProgramEntryFailsInsteadOfSilentNoOutput()
    {
        var path = WriteScript(
            "program-entry.linq",
            "<Query Kind=\"Program\" />\n\nstatic void Main(string[] args)\n{\n    Console.WriteLine(\"program\");\n}");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var parsed = ArgParser.Parse(["-lang=statements", "-noinfo", path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.Contains("-lang", stderr.ToString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, stdout.ToString().Trim());
    }

    /// <summary>脚本路径之后的参数必须真的送进 Program 模式入口，而不是解析完就丢掉。</summary>
    [Fact]
    public async Task ScriptArgumentsReachProgramEntry()
    {
        var path = WriteScript(
            "args.linq",
            "<Query Kind=\"Program\" />\n\nstatic void Main(string[] args)\n{\n    Console.WriteLine(\"args=\" + string.Join(\"|\", args));\n}");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var parsed = ArgParser.Parse(["-noinfo", path, "alpha", "beta"]);

        var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        Assert.Contains("args=alpha|beta", stdout.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>Dump(toGrid: true)</c> 必须是真正的网格块：JSON 消费方解析不了 HTML 横表，
    /// 只给 <c>html</c> 等于让它们自己去扒单元格。
    /// </summary>
    [Fact]
    public async Task DumpToGridEmitsStructuredGridPayload()
    {
        var path = WriteScript(
            "togrid.linq",
            "<Query Kind=\"Statements\" />\n\nnew { Id = 1, Name = \"Ada\" }.Dump(toGrid: true);");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var parsed = ArgParser.Parse(["-format=json", "-noinfo", path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        using var json = JsonDocument.Parse(stdout.ToString());
        var chunk = json.RootElement.EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "Grid");
        var grid = chunk.GetProperty("grid");
        Assert.Equal(
            ["Id", "Name"],
            grid.GetProperty("columns").EnumerateArray().Select(column => column.GetString()));
        var row = grid.GetProperty("rows")[0];
        Assert.Equal("1", row[0].GetString());
        Assert.Equal("Ada", row[1].GetString());
        Assert.Equal(1, grid.GetProperty("totalRows").GetInt32());
    }

    /// <summary>
    /// 默认渲染就是横表的匿名对象同样要给网格载荷：它与 <c>toGrid</c> 出来的是同一张表，
    /// 只有匿名对象在 JSON 里退回 HTML 会让「按 kind=Grid 取表」的消费方漏数据。
    /// </summary>
    [Fact]
    public async Task AnonymousDumpEmitsStructuredGridPayload()
    {
        var path = WriteScript(
            "anonymous.linq",
            "<Query Kind=\"Statements\" />\n\nnew { Id = 7 }.Dump();");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var parsed = ArgParser.Parse(["-format=json", "-noinfo", path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        using var json = JsonDocument.Parse(stdout.ToString());
        var chunk = json.RootElement.EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "Grid");
        var grid = chunk.GetProperty("grid");
        Assert.Equal(["Id"], grid.GetProperty("columns").EnumerateArray().Select(column => column.GetString()));
        Assert.Equal("7", grid.GetProperty("rows")[0][0].GetString());
    }

    [Fact]
    public async Task JsonOutputIsValidAndKeepsChinese()
    {
        var path = WriteScript("cn.linq", "\"中文测试\"");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var parsed = ArgParser.Parse(["-format=json", path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, new StringWriter(), CancellationToken.None);

        Assert.Equal(ExitCodes.Success, exit);
        using var json = JsonDocument.Parse(stdout.ToString());
        var first = json.RootElement.EnumerateArray().First();
        Assert.Contains("中文测试", first.GetProperty("text").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TextOutputPlacesDumpTitleOnTheSameLineAsBody()
    {
        var path = WriteScript(
            "title.linq",
            "<Query Kind=\"Statements\" />\n\nnew { A = 1 }.Dump(\"row\");");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var parsed = ArgParser.Parse([path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, new StringWriter(), CancellationToken.None);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(
            string.Join(Environment.NewLine, "row: {", "  \"A\": 1", "}"),
            stdout.ToString().Trim());
    }

    [Fact]
    public async Task TextOutputKeepsEmptyStringAsBlankLineInsteadOfHtml()
    {
        var path = WriteScript(
            "empty.linq",
            "<Query Kind=\"Statements\" />\n\n\"\".Dump();");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var parsed = ArgParser.Parse([path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, new StringWriter(), CancellationToken.None);

        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(string.Empty, stdout.ToString().Trim());
    }

    [Fact]
    public async Task CsvOutputUsesInvariantCultureUnderGermanCulture()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            CultureInfo.CurrentUICulture = new CultureInfo("de-DE");

            var path = WriteScript("culture.linq", "1.5");
            using var app = CreateApp();

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            var parsed = ArgParser.Parse(["-format=csv", "-noinfo", path]);
            var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

            Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
            var output = stdout.ToString();
            Assert.Contains("1.5", output, StringComparison.Ordinal);
            Assert.DoesNotContain("1,5", output, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Fact]
    public async Task JsonAndCsvKeepRootDatesInvariantUnderGermanCulture()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            CultureInfo.CurrentUICulture = new CultureInfo("de-DE");

            var path = WriteScript(
                "culture-date.linq",
                "<Query Kind=\"Statements\" />\n\nnew DateTime(2026, 1, 2, 3, 4, 5);");
            using var app = CreateApp();

            var csv = new StringWriter();
            var csvExit = await app.RunAsync(
                ArgParser.Parse(["-format=csv", "-noinfo", path]).Args!,
                csv,
                new StringWriter(),
                CancellationToken.None);
            Assert.Equal(ExitCodes.Success, csvExit);
            Assert.Contains("2026-01-02 03:04:05", csv.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain("02.01.2026", csv.ToString(), StringComparison.Ordinal);

            var jsonOut = new StringWriter();
            var jsonExit = await app.RunAsync(
                ArgParser.Parse(["-format=json", "-noinfo", path]).Args!,
                jsonOut,
                new StringWriter(),
                CancellationToken.None);
            Assert.Equal(ExitCodes.Success, jsonExit);
            using var json = JsonDocument.Parse(jsonOut.ToString());
            Assert.Equal(
                "2026-01-02 03:04:05",
                json.RootElement.EnumerateArray().Single().GetProperty("text").GetString());
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Fact]
    public async Task UnknownConnectionFailsWithUsageCode()
    {
        var path = WriteScript("hello.linq", "\"hello\"");
        using var app = CreateApp();

        var stderr = new StringWriter();
        var parsed = ArgParser.Parse(["-cx=missing", path]);

        var exit = await app.RunAsync(parsed.Args!, new StringWriter(), stderr, CancellationToken.None);

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.Contains("missing", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SqlQueryUsesNamedConnectionAndEmitsGridJson()
    {
        var database = WriteSampleDatabase();
        WriteConnections(database);
        var path = WriteScript(
            "query.linq",
            "<Query Kind=\"Sql\">\n  <Name>SQL</Name>\n</Query>\n\nselect Id, Name from Items");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var parsed = ArgParser.Parse(["-cx=Sample", "-format=json", path]);
        var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        using var json = JsonDocument.Parse(stdout.ToString());
        var chunk = json.RootElement.EnumerateArray().First();
        Assert.Equal("Grid", chunk.GetProperty("kind").GetString());
        var grid = chunk.GetProperty("grid");
        Assert.Equal("Id", grid.GetProperty("columns")[0].GetString());
        Assert.Equal("Ada", grid.GetProperty("rows")[0][1].GetString());
    }

    [Fact]
    public async Task SqlQueryWithoutConnectionFailsWithUsageCode()
    {
        var path = WriteScript(
            "plain-sql.linq",
            "<Query Kind=\"Sql\">\n  <Name>SQL</Name>\n</Query>\n\nselect 1 as Value");
        using var app = CreateApp();

        var stderr = new StringWriter();
        var exit = await app.RunAsync(
            ArgParser.Parse([path]).Args!,
            new StringWriter(),
            stderr,
            CancellationToken.None);

        Assert.Equal(ExitCodes.Usage, exit);
        Assert.Contains("-cx", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SqlQueryUsesConnectionDeclaredInScriptHeader()
    {
        var database = WriteSampleDatabase();
        var id = WriteConnections(database);
        var path = WriteScript(
            "header-query.linq",
            $"<Query Kind=\"Sql\">\n  <Connection>\n    <ID>{id:D}</ID>\n    <DisplayName>Sample</DisplayName>\n  </Connection>\n</Query>\n\nselect Id, Name from Items");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await app.RunAsync(
            ArgParser.Parse(["-format=json", path]).Args!,
            stdout,
            stderr,
            CancellationToken.None);

        // 不带 -cx：连接来自脚本头部，与 GUI 保存的文件行为一致。
        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        using var json = JsonDocument.Parse(stdout.ToString());
        var chunk = json.RootElement.EnumerateArray().First();
        Assert.Equal("Grid", chunk.GetProperty("kind").GetString());
        Assert.Equal("Ada", chunk.GetProperty("grid").GetProperty("rows")[0][1].GetString());
    }

    [Fact]
    public async Task CSharpQueryUsesHeaderConnectionForDatabaseOpen()
    {
        var database = WriteSampleDatabase();
        WriteConnections(database);
        // 头部只写显示名（GUI 重命名连接后 ID 可能对不上），按名字回退匹配。
        var path = WriteScript(
            "header-csharp.linq",
            """
            <Query Kind="Statements">
              <Connection>
                <DisplayName>Sample</DisplayName>
              </Connection>
            </Query>

            using var db = Database.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "select count(*) from Items";
            cmd.ExecuteScalar().Dump();
            """);
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await app.RunAsync(
            ArgParser.Parse(["-format=json", path]).Args!,
            stdout,
            stderr,
            CancellationToken.None);

        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        Assert.Contains("\"1\"", stdout.ToString(), StringComparison.Ordinal);
    }

    private LprunApp CreateApp() => new(
        new RoslynQueryCompiler(),
        new QuerySessionFactory(
            connectionFactory: EfCoreDrivers.CreateConnectionFactory(),
            formatOptions: FormatOptions.Default with { EmitGridPayload = true }),
        packageRestorer: null,
        Path.Combine(_dir, "connections.json"));

    private string WriteSampleDatabase()
    {
        var database = Path.Combine(_dir, "sample.db");
        using var connection = new SqliteConnection($"Data Source={database}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "create table Items (Id integer, Name text); insert into Items values (1, 'Ada');";
        command.ExecuteNonQuery();
        return database;
    }

    /// <summary>写连接清单并返回示例连接的 ID（脚本头部按 ID 匹配时要用）。</summary>
    private Guid WriteConnections(string database)
    {
        var id = Guid.NewGuid();
        var json = $$"""
            {
              "version": 1,
              "connections": [
                {
                  "id": "{{id:D}}",
                  "name": "Sample",
                  "driverId": "lp.efcore.sqlite",
                  "connectionString": "Data Source={{database.Replace("\\", "\\\\", StringComparison.Ordinal)}}"
                }
              ]
            }
            """;
        File.WriteAllText(Path.Combine(_dir, "connections.json"), json);
        return id;
    }

    private string WriteScript(string name, string code)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, code);
        return path;
    }
}
