using System.Collections.Concurrent;
using System.Diagnostics;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.Diagnostics.Tests;

/// <summary>
/// 上报通道的并发与资源边界：多线程风暴、分组/最近列表容量、限流、sink 重入、释放竞态，
/// 以及稳态上报的分配与耗时上限。
/// </summary>
/// <remarks>
/// 并发断言用的是「总数守恒」而不是「顺序」：同一指纹的风暴必须写出恰好一条，且每条调用都被
/// 记进分组计数 —— 这两个数字对不上就说明锁没罩住计数。
/// </remarks>
public sealed class ErrorReporterConcurrencyTests
{
    [Fact]
    public void ConcurrentStormOnOneFingerprintWritesOnceAndCountsEveryCall()
    {
        var sink = new CountingSink();
        using var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        var context = new ErrorContext { Source = ErrorSource.Plugin, PluginId = "sample.concurrent" };

        Parallel.For(0, 2000, _ => reporter.Report(new InvalidOperationException("same failure"), context));

        Assert.Single(sink.Reports);
        var group = Assert.Single(reporter.Groups());
        Assert.Equal(2000, group.Count);
        Assert.Equal(1999, group.SuppressedCount);
    }

    [Fact]
    public void ConcurrentDistinctFailuresStayWithinCapacity()
    {
        var sink = new CountingSink();
        using var reporter = new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            [sink],
            new ErrorReporterOptions
            {
                MaxGroups = 32,
                RecentCapacity = 16,
                DedupeWindow = TimeSpan.Zero,
                RateLimitPerMinute = 0,
            });

        Parallel.For(0, 2000, index =>
            reporter.Report(new InvalidOperationException($"failure-{index}"), "App"));

        Assert.True(reporter.Groups(1000).Count <= 32, $"分组数 {reporter.Groups(1000).Count} 超过上限 32");
        Assert.True(reporter.Recent(1000).Count <= 16, $"最近列表 {reporter.Recent(1000).Count} 超过容量 16");
        Assert.All(sink.Reports, report => Assert.Equal(8, report.ReportId.Length));
    }

    [Fact]
    public void RateLimitCapsWritesPerComponent()
    {
        var sink = new CountingSink();
        using var reporter = new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            [sink],
            new ErrorReporterOptions { DedupeWindow = TimeSpan.Zero, RateLimitPerMinute = 3 });

        for (var index = 0; index < 20; index++)
        {
            reporter.Report(new InvalidOperationException($"burst-{index}"), "App");
        }

        // 去重关掉后每秒都是「新一轮写出」，能挡住它们的只有限流器。
        Assert.True(sink.Reports.Count <= 3, $"限流 3 条/分钟，实际写出 {sink.Reports.Count} 条");
    }

    [Fact]
    public async Task ReentrantQueriesFromASinkDoNotDeadlock()
    {
        var sink = new ReentrantSink();
        using var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        sink.Reporter = reporter;

        var report = Task.Run(() => reporter.Report(new InvalidOperationException("reentrant"), "App"));

        // sink 在 Write 里回调 Groups()：只要投递在锁外就不会死锁。
        var finished = await Task.WhenAny(report, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(report, finished);
        Assert.NotEqual("--------", await report);
        Assert.Equal(1, sink.SeenGroups);
    }

    [Fact]
    public void DisposingWhileReportingNeverThrows()
    {
        var failures = new ConcurrentQueue<Exception>();
        for (var round = 0; round < 20; round++)
        {
            var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [new CountingSink()]);
            Parallel.For(0, 50, index =>
            {
                try
                {
                    reporter.Report(new InvalidOperationException($"dispose race {index}"), "App");
                }
                catch (Exception exception)
                {
                    failures.Enqueue(exception);
                }
                finally
                {
                    reporter.Dispose();
                }
            });
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void SteadyStateReportingStaysWithinAllocationAndLatencyCeiling()
    {
        var sink = new CountingSink();
        using var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        var context = new ErrorContext { Source = ErrorSource.Kernel, ComponentId = "Budget" };
        var exception = new InvalidOperationException("warmup");
        for (var index = 0; index < 100; index++)
        {
            reporter.Report(exception, context);
        }

        var before = GC.GetTotalAllocatedBytes(precise: true);
        var stopwatch = Stopwatch.StartNew();
        for (var index = 0; index < 1000; index++)
        {
            reporter.Report(exception, context);
        }

        stopwatch.Stop();
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        // ponytail: 去重后的热路径按「1000 次 < 32 MB 分配、< 2 s」设天花板，实测远低于此；
        // 只拦量级回退（例如每次上报都拼一遍完整堆栈字符串），不做精确基准。
        Assert.True(allocated < 32L * 1024 * 1024, $"1000 次上报分配 {allocated / 1024} KB，超过 32 MB 上限");
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"1000 次上报耗时 {stopwatch.ElapsedMilliseconds} ms，超过 2 s 上限");
        Assert.Single(sink.Reports);
    }

    [Fact]
    public void GcPauseStaysBoundedDuringReportingStorm()
    {
        var sink = new CountingSink();
        using var reporter = new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            [sink],
            new ErrorReporterOptions
            {
                MaxGroups = 256,
                RecentCapacity = 128,
                DedupeWindow = TimeSpan.Zero,
                RateLimitPerMinute = 0,
            });
        var context = new ErrorContext { Source = ErrorSource.Kernel, ComponentId = "GcPause" };
        for (var index = 0; index < 200; index++)
        {
            reporter.Report(new InvalidOperationException($"warmup-{index}"), context);
        }

        var pauseBefore = GC.GetTotalPauseDuration();
        Parallel.For(0, 10_000, index =>
            reporter.Report(new InvalidOperationException($"storm-{index}"), context));
        var pause = GC.GetTotalPauseDuration() - pauseBefore;

        // ponytail: GC 暂停时长是进程级的，同进程里并行跑的其它测试也会算进来，所以只卡量级
        // （2 万到 1 万次上报累计 < 2 s），拦的是「每次上报都逼出一次 full GC」这类回退，
        // 不是精确的 STW 基准。要分代/分线程的细分数据得上 dotnet-trace。
        Assert.True(
            pause < TimeSpan.FromSeconds(2),
            $"1 万次上报累计 GC 暂停 {pause.TotalMilliseconds:F0} ms，超过 2 s 上限");
        Assert.True(reporter.Groups(1000).Count <= 256, "风暴后分组数超过 MaxGroups");
    }

    [Fact]
    public void DisposedReporterBecomesUnreachableAndReleasesItsHeap()
    {
        var baseline = GC.GetTotalMemory(forceFullCollection: true);
        var weak = CreateDisposeReportedReporter();

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        var retained = GC.GetTotalMemory(forceFullCollection: true) - baseline;

        // 内存 dump 的轻量替代：可达性 + 堆差值。上报器若被静态根（事件订阅、缓存）攥住，
        // WeakReference 就会活着；若内部把每份报告都留了下来，堆差值会冲到几十 MB。
        Assert.False(weak.IsAlive, "上报器释放后仍被某个静态根持有");
        Assert.True(retained < 32L * 1024 * 1024, $"释放后仍多占 {retained / 1024 / 1024} MB 堆");
    }

    /// <summary>在独立方法里造/用/放，避免 JIT 把局部变量的存活期拖到调用方。</summary>
    private static WeakReference CreateDisposeReportedReporter()
    {
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [new CountingSink()]);
        Parallel.For(0, 2000, index =>
            reporter.Report(new InvalidOperationException($"leak-{index}"), "App"));
        Assert.NotEmpty(reporter.Groups());

        var weak = new WeakReference(reporter);
        reporter.Dispose();
        return weak;
    }

    private class CountingSink : IErrorSink
    {
        private readonly ConcurrentQueue<ErrorReport> _reports = new();

        public IReadOnlyList<ErrorReport> Reports => _reports.ToArray();

        public virtual void Write(ErrorReport report) => _reports.Enqueue(report);

        public void Flush()
        {
        }
    }

    /// <summary>在写报告的过程中回头查询上报器：验证投递不在锁里。</summary>
    private sealed class ReentrantSink : CountingSink
    {
        public ErrorReporter? Reporter { get; set; }

        public int SeenGroups { get; private set; }

        public override void Write(ErrorReport report)
        {
            SeenGroups = Reporter?.Groups().Count ?? 0;
            base.Write(report);
        }
    }
}
