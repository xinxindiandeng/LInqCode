using LinqCode.Abstractions.Results;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Runner;
using LinqCode.Core.Queries;
using LinqCode.Drivers.EFCore;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Xunit;

namespace LinqCode.Cli.Tests;

/// <summary>
/// 语言模式与文本输出的边界：<c>-lang=sql</c> 与「HTML 块不能原样倒进终端」。
/// </summary>
/// <remarks>
/// 两条都是「格式/语言解析与真实能力不一致」的问题：
/// <list type="bullet">
/// <item>SQL 查询在 CLI 里本来就能跑（脚本头 <c>&lt;Query Kind="Sql"&gt;</c> 会被识别），
/// 但 <c>-lang=sql</c> 被拒 —— 同一件事两个入口两种答案；</item>
/// <item>HTML-only 的块（<c>Util.RawHtml</c> / <c>HorizontalRun</c>）在 text 模式下
/// 没有文本副本，于是终端里直接打出标签。</item>
/// </list>
/// </remarks>
public sealed class CliLanguageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-cli-lang-" + Guid.NewGuid().ToString("N"));

    public CliLanguageTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("SQL")]
    [InlineData("Sql")]
    public void SqlIsAnAcceptedLanguage(string value)
    {
        var parsed = ArgParser.Parse([$"-lang={value}", "script.linq"]);

        Assert.Null(parsed.Error);
        Assert.Equal(QueryKind.Sql, parsed.Args!.Language);
    }

    [Fact]
    public void UnknownLanguageErrorListsSqlAmongChoices()
    {
        var parsed = ArgParser.Parse(["-lang=klingon", "script.linq"]);

        Assert.NotNull(parsed.Error);
        Assert.Contains("sql", parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HtmlOnlyBlockDoesNotLeakMarkupIntoTextOutput()
    {
        var path = WriteScript(
            "raw-html.linq",
            "<Query Kind=\"Statements\" />\n\nUtil.RawHtml(\"<b>粗体</b>\");");
        using var app = CreateApp();

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var parsed = ArgParser.Parse(["-noinfo", path]);

        var exit = await app.RunAsync(parsed.Args!, stdout, stderr, CancellationToken.None);

        var text = stdout.ToString();
        Assert.True(exit == ExitCodes.Success, $"exit={exit}: {stderr}");
        Assert.Contains("粗体", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", text, StringComparison.Ordinal);
    }

    private LprunApp CreateApp() => new(
        new RoslynQueryCompiler(),
        new QuerySessionFactory(
            connectionFactory: EfCoreDrivers.CreateConnectionFactory(),
            formatOptions: FormatOptions.Default with { EmitGridPayload = true }),
        packageRestorer: null,
        Path.Combine(_dir, "connections.json"));

    private string WriteScript(string name, string code)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, code);
        return path;
    }
}
