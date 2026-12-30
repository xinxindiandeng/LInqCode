using System.Text.RegularExpressions;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Controls;
using LinqCode.Runtime.Execution;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 端到端：一段带交互控件的真脚本，跑起来之后结果区能点、点了真的会跑到处理器。
/// </summary>
/// <remarks>
/// 这一组用例要证明的是三件事，缺一件「交互」就是假的：
/// <list type="number">
/// <item>脚本编得过、跑得起来，结果区 HTML 里带 <c>data-lp-ctl</c>（画面上是能点的控件）；</item>
/// <item>带处理器的脚本<b>不会跑完就结束</b>（否则点了没反应）；</item>
/// <item>宿主投一条点击事件进去，处理器确实执行、并且把结果写回了结果区。</item>
/// </list>
/// </remarks>
public sealed class InteractiveScriptTests
{
    // 交互脚本用例的超时预算：20 秒在 14 个测试工程并行跑时会被进程启动/编译争抢拖超
    // （审计 2026-12-30 复现过一次假红）。脚本「不该挂住」这件事仍由 45 秒硬上限兜底。
    private static readonly TimeSpan InteractiveTimeout = TimeSpan.FromSeconds(45);

    [Fact]
    public async Task ScriptWithHandlerKeepsRunningAndHandlesClick()
    {
        var document = QueryDocument.Parse("""
            using LINQPad.Controls;

            var count = 0;
            var button = new Button("点我", b => { count++; ("点了 " + count).Dump(); });
            button.Dump();
            """);

        var sink = new CollectingSink();
        await using var session = CreateSession();
        // 结果区接管：保活的前提是「有人能把点击送进来」。真实前端在运行前做这件事
        // （QueryRunCoordinator 调 AttachCommandHost），测试里用替身占这个位置。
        session.AttachCommandHost(ResultArea.StandIn());
        await session.StartAsync(CancellationToken.None);

        using var cts = new CancellationTokenSource(InteractiveTimeout);
        var run = session.ExecuteAsync("interactive-1", await CompileAsync(document), sink, cts.Token);

        // 1. 结果区画出了能点的控件。
        var controlId = await WaitForControlIdAsync(sink).ConfigureAwait(true);
        Assert.NotNull(controlId);

        // 2. 脚本没有结束：ExecuteAsync 还挂着。
        Assert.False(run.IsCompleted);

        // 3. 投一条点击事件，处理器把结果写回结果区。
        var dispatcher = ScriptSessions.Find("interactive-1");
        Assert.NotNull(dispatcher);
        Assert.True(dispatcher.Post(new ControlEvent(controlId, ControlEventKind.Click)));

        await WaitUntilAsync(
            () => sink.Chunks.Any(chunk => chunk.Html?.Contains("点了 1", StringComparison.Ordinal) == true),
            TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.True(dispatcher.IsRendered || dispatcher.AttachedCount > 0);

        // 4. 用户按停止 → 查询以「取消」收尾（不是「完成」：界面颜色依赖这个区别）。
        await cts.CancelAsync().ConfigureAwait(true);
        var summary = await run.ConfigureAwait(true);
        Assert.Equal(QueryStatus.Cancelled, summary.Status);
    }

    [Fact]
    public async Task StopRunningEndsTheSessionWithoutInteraction()
    {
        var document = QueryDocument.Parse("""
            using LINQPad;
            using LINQPad.Controls;

            var button = new Button("点我", b => { });
            button.Dump();
            Util.StopRunning();
            ("结束").Dump();
            """);

        var sink = new CollectingSink();
        await using var session = CreateSession();
        await session.StartAsync(CancellationToken.None);

        using var cts = new CancellationTokenSource(InteractiveTimeout);
        var summary = await session.ExecuteAsync("interactive-2", await CompileAsync(document), sink, cts.Token)
            .ConfigureAwait(true);

        // StopRunning 之后不该因为「页面上还有个绑了处理器的按钮」继续挂着。
        Assert.Equal(QueryStatus.Completed, summary.Status);
        Assert.Contains(sink.Chunks, chunk => chunk.Html?.Contains("结束", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task ScriptWithoutHandlersFinishesImmediately()
    {
        var document = QueryDocument.Parse("""
            using LINQPad.Controls;

            new TextBox("只是画出来").Dump();
            ("完成").Dump();
            """);

        var sink = new CollectingSink();
        await using var session = CreateSession();
        await session.StartAsync(CancellationToken.None);

        using var cts = new CancellationTokenSource(InteractiveTimeout);
        var summary = await session.ExecuteAsync("interactive-3", await CompileAsync(document), sink, cts.Token)
            .ConfigureAwait(true);

        // 没绑处理器就不该保活：静态渲染的控件不该把查询挂住。
        Assert.Equal(QueryStatus.Completed, summary.Status);
        Assert.Contains(sink.Chunks, chunk => chunk.Html?.Contains("data-lp-ctl=", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task HandlerWithoutResultAreaFinishesInsteadOfHanging()
    {
        // 同一段带处理器的脚本，唯一的差别是没人接管结果区 —— CLI 与批处理就是这种环境。
        // 旧行为：保活循环等一个永远不会来的点击，lprun 实测 30 秒超时被杀、exit=124。
        var document = QueryDocument.Parse("""
            using LINQPad.Controls;

            var button = new Button("点我", b => { });
            button.Dump();
            ("脚本结束了").Dump();
            """);

        var sink = new CollectingSink();
        await using var session = CreateSession();
        await session.StartAsync(CancellationToken.None);

        using var cts = new CancellationTokenSource(InteractiveTimeout);
        var summary = await session.ExecuteAsync("interactive-4", await CompileAsync(document), sink, cts.Token)
            .ConfigureAwait(true);

        // 没有结果区时「画出来的按钮」只是静态 HTML：不该因此把查询挂住，也不该算失败。
        Assert.Equal(QueryStatus.Completed, summary.Status);
        Assert.Contains(sink.Chunks, chunk => chunk.Html?.Contains("脚本结束了", StringComparison.Ordinal) == true);
        Assert.Contains(sink.Chunks, chunk => chunk.Html?.Contains("data-lp-ctl=", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void ReadLineWithoutHostReturnsEmptyInsteadOfHanging()
    {
        // 没有结果区可输入时立刻返回空串：返回 null 会让调用方 NRE，挂住则会让脚本永远不结束。
        Assert.Equal(string.Empty, LINQPad.Util.ReadLine("提示"));
    }

    private static LocalQuerySession CreateSession() =>
        new(new ExecutionOptions { UseProcessIsolation = false });

    private static async Task<CompiledQuery> CompileAsync(QueryDocument document)
    {
        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N")));

        var compiled = await compiler.CompileAsync(
            document,
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None).ConfigureAwait(true);

        Assert.True(
            compiled.IsSuccess,
            string.Join(Environment.NewLine, compiled.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.NotNull(compiled.Query);
        return compiled.Query;
    }

    /// <summary>等结果区里出现第一个控件 id（脚本边跑边输出，所以只能等）。</summary>
    private static async Task<string?> WaitForControlIdAsync(CollectingSink sink)
    {
        string? found = null;
        await WaitUntilAsync(
            () =>
            {
                foreach (var chunk in sink.Chunks)
                {
                    if (chunk.Html is not { } html)
                    {
                        continue;
                    }

                    var match = ControlIdPattern().Match(html);
                    if (match.Success)
                    {
                        found = match.Groups[1].Value;
                        return true;
                    }
                }

                return false;
            },
            TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        return found;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(50).ConfigureAwait(true);
        }

        Assert.Fail($"等待超时（{timeout.TotalSeconds:0} 秒）：条件始终不成立。");
    }

    private static Regex ControlIdPattern() => new("data-lp-ctl=\"(lpctl-\\d+)\"", RegexOptions.Compiled);

    /// <summary>结果区替身：这个用例只关心「有没有人接管」，命令本身不执行。</summary>
    private sealed class ResultArea : IControlCommandHost
    {
        public static ResultArea StandIn() => new();

        public Task<ControlCommandResult> RunCommandAsync(
            string queryId,
            ControlCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(ControlCommandResult.Done());
    }

    private sealed class CollectingSink : IResultSink
    {
        private readonly Lock _gate = new();
        private readonly List<ResultChunk> _chunks = [];

        public IReadOnlyList<ResultChunk> Chunks
        {
            get
            {
                lock (_gate)
                {
                    return [.. _chunks];
                }
            }
        }

        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _chunks.Add(chunk);
            }

            return Task.CompletedTask;
        }

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
