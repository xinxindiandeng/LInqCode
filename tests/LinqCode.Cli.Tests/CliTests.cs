using LINQPad;
using System.Globalization;
using System.Text.Json;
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
        var database = Path.Combine(_dir, "sample.db");
        using (var connection = new SqliteConnection($"Data Source={database}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "create table Items (Id integer, Name text); insert into Items values (1, 'Ada');";
            command.ExecuteNonQuery();
        }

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

    private LprunApp CreateApp() => new(
        new RoslynQueryCompiler(),
        new QuerySessionFactory(connectionFactory: EfCoreDrivers.CreateConnectionFactory()),
        packageRestorer: null,
        Path.Combine(_dir, "connections.json"));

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

    private string WriteScript(string name, string code)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, code);
        return path;
    }
}
