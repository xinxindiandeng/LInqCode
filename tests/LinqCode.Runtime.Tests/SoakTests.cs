using System.Diagnostics;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Xunit;
using Xunit.Abstractions;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 夜间 soak：同一个进程里反复「编译 → 执行」，看内存与耗时是否随迭代爬升。
/// </summary>
/// <remarks>
/// 归到 <c>Category=Soak</c>，常规 CI 用 <c>--filter "Category!=Soak"</c> 排除，
/// 只有 <c>.github/workflows/soak.yml</c> 会跑它 —— 那里没有其它测试类并行，
/// 堆数字才是干净的。迭代次数由 <c>LINQCODE_SOAK_ITERATIONS</c> 调，
/// 默认档小到本地也能跑完，夜间档拉到数百次。
/// </remarks>
[Trait("Category", "Soak")]
public sealed class SoakTests
{
    private const string Script = "Enumerable.Range(0, 2000).Select(index => index * 2).Sum()";

    private readonly ITestOutputHelper _output;

    public SoakTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task RepeatedCompileAndExecuteDoesNotDrift()
    {
        var iterations = ReadIterations();
        const int warmup = 5;

        var compiler = new RoslynQueryCompiler(
            cacheRoot: Path.Combine(Path.GetTempPath(), "lp-soak", Guid.NewGuid().ToString("N")));
        var sink = new CollectingSink();
        await using var session = new LocalQuerySession(new ExecutionOptions { UseProcessIsolation = false });
        await session.StartAsync(CancellationToken.None);

        var durations = new List<double>(iterations);
        long baselineHeap = 0;
        long finalHeap = 0;

        for (var index = 0; index < warmup + iterations; index++)
        {
            var stopwatch = Stopwatch.StartNew();
            var compiled = await compiler.CompileAsync(
                QueryDocument.Parse(Script),
                new CompileOptions { QueryDirectory = Path.GetTempPath() },
                CancellationToken.None);
            Assert.True(compiled.IsSuccess, string.Join(Environment.NewLine, compiled.Diagnostics.Select(d => d.Message)));
            Assert.NotNull(compiled.Query);

            var summary = await session.ExecuteAsync("soak", compiled.Query, sink, CancellationToken.None);
            stopwatch.Stop();
            Assert.Equal(QueryStatus.Completed, summary.Status);

            if (index < warmup)
            {
                continue;
            }

            durations.Add(stopwatch.Elapsed.TotalMilliseconds);
            if (index == warmup)
            {
                baselineHeap = GC.GetTotalMemory(forceFullCollection: true);
            }

            finalHeap = GC.GetTotalMemory(forceFullCollection: true);
        }

        var growth = finalHeap - baselineHeap;
        var head = durations.Take(10).Average();
        var tail = durations.TakeLast(10).Average();
        _output.WriteLine($"迭代 {iterations} 次：首段 {head:F0} ms/次，末段 {tail:F0} ms/次，堆增长 {growth / 1024} KB");

        // ponytail: 门槛全按量级写 —— 单次迭代正常在百毫秒级，泄漏一次迭代的编译产物是 MB 级，
        // 两条断言都能在一个数量级的偏差上报警，而不会被 CI 抖动带偏。
        Assert.True(growth < 64L * 1024 * 1024, $"{iterations} 次迭代后堆仍增长 {growth / 1024} KB，疑似泄漏");
        Assert.True(
            tail < Math.Max(head * 3, head + 200),
            $"每次耗时从 {head:F0} ms 涨到 {tail:F0} ms，疑似随迭代变慢");
    }

    private static int ReadIterations() =>
        int.TryParse(Environment.GetEnvironmentVariable("LINQCODE_SOAK_ITERATIONS"), out var configured) && configured > 0
            ? configured
            : 30;

    /// <summary>只要把结果咽下去，不保留 —— 保留就等于每次迭代多留一份结果，测不出泄漏。</summary>
    private sealed class CollectingSink : IResultSink
    {
        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
