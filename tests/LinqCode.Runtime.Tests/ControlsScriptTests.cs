using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 端到端：一段真脚本（带 <c>using LINQPad.Controls;</c>）经真实编译与执行后，结果区里确实有控件。
/// </summary>
/// <remarks>
/// 与 <see cref="ControlsRenderingTests"/> 的区别：那些测试直接调 <c>ToHtml()</c>，
/// 证明的是「渲染函数对」；这里要证明的是「脚本能编过、能跑起来、结果落到结果区」——
/// 少了任一半，屏幕上都可能是一片空白。
/// </remarks>
public sealed class ControlsScriptTests
{
    [Fact]
    public async Task ScriptUsingControlsNamespaceCompilesAndRenders()
    {
        var document = QueryDocument.Parse("""
            using LINQPad.Controls;

            var table = new Table();
            table.Rows.Add(new TableRow(true, new TableCell(new Span("名称")), new TableCell(new Span("数量"))));
            table.Rows.Add(new TableRow(new TableCell(new Span("苹果")), new TableCell(new Span("3"))));
            table.Dump();
            """);

        var chunks = await CompileAndRunAsync(document);

        Assert.Contains(chunks, chunk => chunk.Html?.Contains("<table", StringComparison.Ordinal) == true);
        Assert.Contains(chunks, chunk => chunk.Html?.Contains("<th", StringComparison.Ordinal) == true);
        Assert.Contains(chunks, chunk => chunk.Html?.Contains("苹果", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task ControlsAndUtilHelpersCanBeMixedInOneScript()
    {
        // 两件事一起守：(1) 脚本自己写 using LINQPad; 不能和默认清单撞成 CS0105；
        // (2) Util.Markdown 返回的是控件，能直接塞进 Div —— 参考实现的返回类型就是 MarkdownViewer。
        var document = QueryDocument.Parse("""
            using LINQPad;
            using LINQPad.Controls;

            var panel = new Div(new Span("说明："), Util.Markdown("**42** 单"));
            panel.Dump();
            """);

        var chunks = await CompileAndRunAsync(document);

        Assert.Contains(chunks, chunk => chunk.Html?.Contains("<div", StringComparison.Ordinal) == true);
        Assert.Contains(chunks, chunk => chunk.Html?.Contains("<strong>42</strong>", StringComparison.Ordinal) == true);
    }

    private static async Task<List<ResultChunk>> CompileAndRunAsync(QueryDocument document)
    {
        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));

        var compiled = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);

        Assert.True(
            compiled.IsSuccess,
            string.Join(Environment.NewLine, compiled.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.NotNull(compiled.Query);

        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);
        var summary = await session.ExecuteAsync("test", compiled.Query, sink, CancellationToken.None);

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
