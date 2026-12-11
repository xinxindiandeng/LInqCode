using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 表达式模式的自动输出只能发生一次：<c>Dump</c> 系列、<c>Chart</c>、<c>Cmd</c>、
/// <c>Util.Try(..., dumpException: true)</c> 自己已经写过结果，外层不能再写一遍；
/// 而写在 lambda 里的 <c>Dump</c> 不改变「整段表达式的值还没输出」这件事，不能被一并抑制。
/// </summary>
public sealed class DumpSuppressionTests
{
    [Fact]
    public async Task ParenthesizedDumpEmitsSingleChunk()
    {
        var chunk = Assert.Single(await CompileAndRunAsync(QueryKind.Expression, "(42.Dump())"));
        Assert.Equal("42", chunk.Text);
    }

    [Fact]
    public async Task NestedDumpInLazyQueryKeepsEachItem()
    {
        var chunks = await CompileAndRunAsync(QueryKind.Expression, "new[] { 1, 2 }.Select(x => x.Dump())");
        Assert.Contains(chunks, chunk => chunk.Text == "1");
        Assert.Contains(chunks, chunk => chunk.Text == "2");
    }

    [Fact]
    public async Task ConditionalAccessDumpEmitsSingleChunk()
    {
        var chunk = Assert.Single(await CompileAndRunAsync(QueryKind.Expression, "((string?)\"xy\")?.Dump()"));
        Assert.Equal("xy", chunk.Text);
    }

    [Fact]
    public async Task ChartExpressionEmitsOnlyChartChunk()
    {
        var chunk = Assert.Single(await CompileAndRunAsync(
            QueryKind.Expression,
            "new[] { (\"a\", 1), (\"b\", 2) }.Chart(p => p.Item1, p => p.Item2)"));
        Assert.Equal(ResultPayloadKind.Chart, chunk.Kind);
    }

    [Fact]
    public async Task NonGenericTaskExpressionEmitsNothing()
    {
        var chunks = await CompileAndRunAsync(QueryKind.Expression, "System.Threading.Tasks.Task.CompletedTask");
        Assert.Empty(chunks);
    }

    [Fact]
    public async Task NullExpressionEmitsNullChunk()
    {
        var chunk = Assert.Single(await CompileAndRunAsync(QueryKind.Expression, "null"));
        Assert.Equal("null", chunk.Text);
    }

    private static async Task<List<ResultChunk>> CompileAndRunAsync(QueryKind kind, string code)
    {
        var document = QueryDocument.Parse($"<Query Kind=\"{kind}\" />{Environment.NewLine}{Environment.NewLine}{code}");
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
        var summary = await session.ExecuteAsync("test", compiled.Query!, sink, CancellationToken.None);
        Assert.Equal(QueryStatus.Completed, summary.Status);
        return sink.Chunks;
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
