using System.Text.Json;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Output;
using Xunit;

namespace LinqCode.Cli.Tests;

/// <summary>
/// <c>-format=json</c> 的错误块不能把本机绝对路径带出去。
/// </summary>
/// <remarks>
/// 日志通道有 <c>Redactor</c>，但 stdout 是另一条路：一份 JSON 里出现
/// <c>G:\学习demo\…\Database.cs</c> 既没给消费方任何有用的东西，也泄露了目录与用户名。
/// 这里测的是真实写出（<see cref="OutputWriter"/>），不是脱敏函数本身。
/// </remarks>
public sealed class JsonErrorOutputTests
{
    [Fact]
    public async Task ErrorDetailsDoNotLeakAbsolutePaths()
    {
        var writer = new StringWriter();
        var sink = new OutputWriter(writer, TextWriter.Null, OutputFormat.Json, showInfo: false);

        await sink.WriteAsync(
            ChunkWithError(
                message: @"打不开 G:\学习demo\CsharpDemo\LinqPadDemo\data\demo.db",
                details: "   at LinqCode.Runtime.Results.Database.Create() in G:\\学习demo\\CsharpDemo\\LinqPadDemo\\src\\LinqCode.Runtime\\Results\\Database.cs:line 47"),
            CancellationToken.None);
        sink.Complete();

        var json = writer.ToString();
        Assert.DoesNotContain(@"G:\学习demo", json, StringComparison.Ordinal);
        Assert.Contains("demo.db", json, StringComparison.Ordinal);
        Assert.Contains("Database.cs", json, StringComparison.Ordinal);
        // 行号不是路径的一部分，不能被一起折叠掉：排查要靠它。
        Assert.Contains("line 47", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JsonScrubsErrorChunkTextAndHtml()
    {
        var writer = new StringWriter();
        var sink = new OutputWriter(writer, TextWriter.Null, OutputFormat.Json, showInfo: false);

        await sink.WriteAsync(
            ChunkWithError(
                message: @"打不开 G:\学习demo\CsharpDemo\LinqPadDemo\data\secret\missing.txt",
                details: null,
                text: @"Could not find a part of the path 'G:\学习demo\CsharpDemo\LinqPadDemo\data\secret\missing.txt'.",
                html: "<p>G:\\学习demo\\CsharpDemo\\LinqPadDemo\\data\\secret\\missing.txt</p>"),
            CancellationToken.None);
        sink.Complete();

        var json = writer.ToString();
        Assert.DoesNotContain(@"G:\学习demo", json, StringComparison.Ordinal);
        Assert.Contains("missing.txt", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CsvScrubsErrorChunkTextAndErrorMessage()
    {
        var writer = new StringWriter();
        var sink = new OutputWriter(writer, TextWriter.Null, OutputFormat.Csv, showInfo: false);
        var message = @"Could not find a part of the path 'G:\学习demo\CsharpDemo\LinqPadDemo\data\secret\missing.txt'.";

        await sink.WriteAsync(
            ChunkWithError(message: message, details: null, text: message),
            CancellationToken.None);
        sink.Complete();

        var csv = writer.ToString();
        Assert.DoesNotContain(@"G:\学习demo", csv, StringComparison.Ordinal);
        Assert.Contains("missing.txt", csv, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MessagesStayReadableAfterScrubbing()
    {
        var writer = new StringWriter();
        var sink = new OutputWriter(writer, TextWriter.Null, OutputFormat.Json, showInfo: false);

        await sink.WriteAsync(
            ChunkWithError(message: "连接超时：请检查网络", details: null),
            CancellationToken.None);
        sink.Complete();

        using var document = JsonDocument.Parse(writer.ToString());
        var chunk = document.RootElement[0];
        var error = chunk.GetProperty("error");

        Assert.Contains("连接超时", error.GetProperty("message").GetString(), StringComparison.Ordinal);
        // 空字段保持 null：脱敏不该把「没有」改写成空串。
        Assert.Equal(JsonValueKind.Null, chunk.GetProperty("text").ValueKind);
        Assert.Equal(JsonValueKind.Null, chunk.GetProperty("html").ValueKind);
        Assert.Equal(JsonValueKind.Null, error.GetProperty("details").ValueKind);
    }

    /// <summary>
    /// CSV 是块级 schema（一行一块），表格块没有 text/html 副本时要把网格载荷塞进 text 列，
    /// 否则 <c>-format=csv</c> 拿到的是一行没有数据的空记录。
    /// </summary>
    [Fact]
    public async Task CsvTextColumnFallsBackToGridPayload()
    {
        var writer = new StringWriter();
        var sink = new OutputWriter(writer, TextWriter.Null, OutputFormat.Csv, showInfo: false);

        await sink.WriteAsync(
            new ResultChunk(
                "query-1",
                1,
                ResultPayloadKind.Grid,
                "订单",
                Text: null,
                Html: null,
                Error: null,
                Timestamp: DateTimeOffset.Now,
                Grid: new GridPayload(["Id", "Name"], [new[] { "1", "Ada" }], 1)),
            CancellationToken.None);
        sink.Complete();

        var lines = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var row = Assert.Single(lines, line => !line.StartsWith("queryId,", StringComparison.Ordinal));
        // Csv.Field 会把 JSON 里的引号翻倍：解回去后必须是一份完整的网格载荷。
        Assert.Contains("\"\"columns\"\":[\"\"Id\"\",\"\"Name\"\"]", row, StringComparison.Ordinal);
        Assert.Contains("\"\"rows\"\":[[\"\"1\"\",\"\"Ada\"\"]]", row, StringComparison.Ordinal);
        Assert.Contains("\"\"totalRows\"\":1", row, StringComparison.Ordinal);
    }

    private static ResultChunk ChunkWithError(
        string message,
        string? details,
        string? text = null,
        string? html = null) =>
        new(
            "query-1",
            1,
            ResultPayloadKind.Text,
            Title: null,
            Text: text,
            Html: html,
            Error: new ErrorPayload("HOST.QUERY_FAILED", "Error.QueryFailed", message, details, "System.IO.IOException"),
            Timestamp: DateTimeOffset.Now);
}
