using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;
using LinqCode.Abstractions.Modules;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.Diagnostics.Tests;

/// <summary>
/// 诊断管道的三段：分类（报不报）、归一（剥包装 + 路径）、限流（每分钟配额）。
/// 这三段原先不存在，“用户 SQL 错不刷屏”只能靠每个调用点自己记得填 IsExpected。
/// </summary>
public sealed class ErrorPipelineTests
{
    [Fact]
    public void CancellationIsNotReported()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        var reportId = reporter.Report(new OperationCanceledException(), new ErrorContext
        {
            ComponentId = "Query",
        });

        Assert.Equal("--------", reportId);
        Assert.Empty(sink.Reports);
    }

    [Fact]
    public void UserScriptParseErrorIsNotReported()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        var reportId = reporter.Report(new QueryParseException("缺少连接头", 3, 7), new ErrorContext
        {
            ComponentId = "QueryFile",
        });

        Assert.Equal("--------", reportId);
        Assert.Empty(sink.Reports);
    }

    [Fact]
    public void ClassifierMapsModuleExceptionToModuleSourceWhenCallerLeftDefault()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        reporter.Report(new ModuleException(ModuleErrorCodes.ActivationFailed, "模块炸了"), new ErrorContext());

        Assert.Equal(ErrorSource.Module, Assert.Single(sink.Reports).Source);
    }

    [Fact]
    public void ClassifierMapsDbExceptionToDriverSourceWhenCallerLeftDefault()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        reporter.Report(new FakeDbException("no such table"), new ErrorContext());

        Assert.Equal(ErrorSource.Driver, Assert.Single(sink.Reports).Source);
    }

    [Fact]
    public void ExplicitSourceIsNotOverriddenByClassifier()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        reporter.Report(new FakeDbException("no such table"), new ErrorContext
        {
            Source = ErrorSource.Plugin,
            PluginId = "test.plugin",
        });

        Assert.Equal(ErrorSource.Plugin, Assert.Single(sink.Reports).Source);
    }

    [Fact]
    public void AggregateExceptionIsUnwrappedToRootCause()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        reporter.Report(
            new AggregateException(new InvalidOperationException("root cause")),
            new ErrorContext { ComponentId = "Kernel" });

        var report = Assert.Single(sink.Reports);
        Assert.Equal(typeof(InvalidOperationException).FullName, report.ExceptionType);
        Assert.Equal("root cause", report.Message);
    }

    [Fact]
    public void TargetInvocationExceptionIsUnwrapped()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        reporter.Report(
            new TargetInvocationException(new ArgumentException("bad arg")),
            new ErrorContext { ComponentId = "Kernel" });

        Assert.Equal("bad arg", Assert.Single(sink.Reports).Message);
    }

    [Fact]
    public void MachinePathsAreReplacedWithTokens()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);
        var temp = Path.GetTempPath();
        var separator = Path.DirectorySeparatorChar;

        reporter.Report(
            new IOException($"无法写入 {temp}lp{separator}cache{separator}x.json"),
            new ErrorContext { ComponentId = "File" });

        var report = Assert.Single(sink.Reports);
        Assert.Contains("%TEMP%", report.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            temp.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            report.Message,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FingerprintTreatsMachinePathAndTokenAsTheSameFailure()
    {
        // 分隔符必须按平台取。Windows 上写死 '\' 恰好没事，但在 Linux/macOS 上
        // TrimEnd('\\') 一个字符也去不掉（临时目录是 "/tmp/"），消息里会留下
        // "/\"，归一化后与 %TEMP% 的展开结果对不上——CI 上就是这么红的。
        var separator = Path.DirectorySeparatorChar;
        var temp = Path.GetTempPath().TrimEnd(separator, Path.AltDirectorySeparatorChar);
        var withPath = new IOException($"无法写入 {temp}{separator}lp{separator}x.json");
        var withToken = new IOException($"无法写入 %TEMP%{separator}lp{separator}x.json");

        var pathFingerprint = ErrorFingerprint.Compute(withPath, ErrorSource.Application, "File");
        var tokenFingerprint = ErrorFingerprint.Compute(withToken, ErrorSource.Application, "File");

        Assert.Equal(tokenFingerprint, pathFingerprint);
    }

    [Fact]
    public void RateLimitCapsEmissionsPerComponent()
    {
        var sink = new CaptureSink();
        var reporter = new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            [sink],
            new ErrorReporterOptions { RateLimitPerMinute = 3 });

        for (var index = 0; index < 10; index++)
        {
            reporter.Report(
                new InvalidOperationException("failure-" + (char)('a' + index)),
                new ErrorContext { ComponentId = "Storm" });
        }

        Assert.Equal(3, sink.Reports.Count);
        Assert.Equal(3, reporter.Recent(100).Count);
    }

    [Fact]
    public void PluginRateLimitIsTighterThanComponentLimit()
    {
        var sink = new CaptureSink();
        var reporter = new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            [sink],
            new ErrorReporterOptions { RateLimitPerMinute = 30, PluginRateLimitPerMinute = 2 });

        for (var index = 0; index < 6; index++)
        {
            reporter.Report(
                new InvalidOperationException("failure-" + (char)('a' + index)),
                new ErrorContext { Source = ErrorSource.Plugin, PluginId = "test.plugin" });
        }

        Assert.Equal(2, sink.Reports.Count);
    }

    [Fact]
    public void ZeroLimitDisablesThrottling()
    {
        var sink = new CaptureSink();
        var reporter = new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            [sink],
            new ErrorReporterOptions { RateLimitPerMinute = 0 });

        for (var index = 0; index < 40; index++)
        {
            reporter.Report(
                new InvalidOperationException("failure-" + (char)('a' + index)),
                new ErrorContext { ComponentId = "Storm" });
        }

        Assert.Equal(40, sink.Reports.Count);
    }

    [Fact]
    public void RateLimiterReopensAfterWindow()
    {
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var limiter = new ErrorRateLimiter(() => now);

        Assert.True(limiter.TryAcquire("App:Test", 2));
        Assert.True(limiter.TryAcquire("App:Test", 2));
        Assert.False(limiter.TryAcquire("App:Test", 2));
        Assert.Equal(1, limiter.SuppressedCount("App:Test"));

        now = now.AddSeconds(61);

        Assert.True(limiter.TryAcquire("App:Test", 2));
    }

    [Fact]
    public void NormalizerKeepsShortTextIntact()
    {
        Assert.Equal(string.Empty, ErrorNormalizer.NormalizePaths(null));
        Assert.Equal("plain message", ErrorNormalizer.NormalizePaths("plain message"));
    }

    private static ErrorReporter CreateReporter(IErrorSink sink) =>
        new(NullLogger<ErrorReporter>.Instance, [sink]);

    private sealed class CaptureSink : IErrorSink
    {
        private readonly ConcurrentQueue<ErrorReport> _reports = new();

        public IReadOnlyList<ErrorReport> Reports => _reports.ToArray();

        public void Write(ErrorReport report) => _reports.Enqueue(report);

        public void Flush()
        {
        }
    }

    /// <summary>DbException 是抽象类，用它验证分类器对「驱动层异常」的推断。</summary>
    private sealed class FakeDbException : DbException
    {
        public FakeDbException(string message)
            : base(message)
        {
        }
    }
}
