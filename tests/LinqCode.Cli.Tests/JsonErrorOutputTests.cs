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
    public async Task MessagesStayReadableAfterScrubbing()
    {
        var writer = new StringWriter();
        var sink = new OutputWriter(writer, TextWriter.Null, OutputFormat.Json, showInfo: false);

        await sink.WriteAsync(
            ChunkWithError(message: "连接超时：请检查网络", details: null),
            CancellationToken.None);
        sink.Complete();

        using var document = JsonDocument.Parse(writer.ToString());
        var error = document.RootElement[0].GetProperty("error");

        Assert.Contains("连接超时", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    private static ResultChunk ChunkWithError(string message, string? details) =>
        new(
            "query-1",
            1,
            ResultPayloadKind.Text,
            Title: null,
            Text: null,
            Html: null,
            Error: new ErrorPayload("HOST.QUERY_FAILED", "Error.QueryFailed", message, details, "System.IO.IOException"),
            Timestamp: DateTimeOffset.Now);
}
