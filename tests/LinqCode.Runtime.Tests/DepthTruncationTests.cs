using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 深度上限必须「说得出自己被切了」：截断本身是设计，静默截断才是缺陷。
/// </summary>
/// <remarks>
/// 旧实现在文本侧把截断节点打成 <c>[]</c> / <c>{}</c>（看起来像空容器），在 HTML 侧打出
/// <c>System.Collections.Generic.List`1[System.Object]</c>（看起来像一段数据）。
/// 两种表现都让用户以为「里面真的没有东西」，而实际是「没有展开」。
/// </remarks>
public sealed class DepthTruncationTests
{
    [Fact]
    public async Task TextOutputMarksTheCut()
    {
        var chunk = await CompileAndRunAsync(
            """new List<object> { new List<object> { new List<object> { "底" } } }.Dump(2);""");

        Assert.Contains("…", chunk.Text ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("底", chunk.Text ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HtmlOutputMarksTheCutWithTheReason()
    {
        var chunk = await CompileAndRunAsync(
            """new List<object> { new List<object> { new List<object> { "底" } } }.Dump(2);""");

        Assert.Contains("lp-truncated", chunk.Html ?? string.Empty, StringComparison.Ordinal);
        // 类型名不该出现在结果区：它是元数据，不是内容。
        Assert.DoesNotContain("System.Object", chunk.Html ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TextOutputStaysJsonShaped()
    {
        // 文本输出被当成「类 JSON」消费（示例脚本的输出就是这样），裸省略号会让它解析不了。
        var chunk = await CompileAndRunAsync(
            """new List<object> { new List<object> { new List<object> { 1 } } }.Dump(2);""");

        using var document = System.Text.Json.JsonDocument.Parse(chunk.Text!);
        Assert.Equal(System.Text.Json.JsonValueKind.Array, document.RootElement.ValueKind);
    }

    private static async Task<ResultChunk> CompileAndRunAsync(string code)
    {
        var document = QueryDocument.Parse($"<Query Kind=\"Statements\" />{Environment.NewLine}{code}");
        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));
        var compiled = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);
        Assert.True(
            compiled.IsSuccess,
            string.Join(Environment.NewLine, compiled.Diagnostics.Select(diagnostic => $"{diagnostic.Id}: {diagnostic.Message}")));

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("depth-test", compiled.Query!, sink, CancellationToken.None);
        Assert.Equal(QueryStatus.Completed, summary.Status);
        return Assert.Single(sink.Chunks);
    }

    private sealed class CollectingSink : IResultSink
    {
        public List<ResultChunk> Chunks { get; } = [];

        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken)
        {
            Chunks.Add(chunk);
            return Task.CompletedTask;
        }

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
