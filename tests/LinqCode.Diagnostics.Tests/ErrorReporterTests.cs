using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Diagnostics.ErrorReporting.Sinks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.Diagnostics.Tests;

public sealed class ErrorReporterTests
{
    [Fact]
    public void ReportCapturesStructuredContextAndIsQueryable()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);
        var exception = new InvalidOperationException("boom");

        var reportId = reporter.Report(exception, new ErrorContext
        {
            Source = ErrorSource.Kernel,
            ModuleId = "lp.query",
            ComponentId = "ModuleManager",
            Operation = "Activate",
        });

        var report = Assert.Single(sink.Reports);
        Assert.Equal(reportId, report.ReportId);
        Assert.Equal(8, report.ReportId.Length);
        Assert.Equal(ErrorSource.Kernel, report.Source);
        Assert.Equal("lp.query", report.ModuleId);
        Assert.Equal("ModuleManager", report.ComponentId);
        Assert.Equal("Activate", report.Operation);
        Assert.StartsWith("v1:", report.Fingerprint);
        Assert.Same(report, reporter.Find(reportId));
        Assert.Single(reporter.Recent());
        Assert.Equal(1, Assert.Single(reporter.Groups()).Count);
    }

    [Fact]
    public void SameFingerprintStormWritesOnceAndCountsSuppression()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);
        var context = new ErrorContext { Source = ErrorSource.Plugin, PluginId = "sample.storm" };

        string? lastId = null;
        for (var index = 0; index < 1000; index++)
        {
            lastId = reporter.Report(new InvalidOperationException("same failure"), context);
        }

        var report = Assert.Single(sink.Reports);
        Assert.Equal(lastId, report.ReportId);
        Assert.Single(reporter.Recent());

        var group = Assert.Single(reporter.Groups());
        Assert.Equal(1000, group.Count);
        Assert.Equal(999, group.SuppressedCount);
        Assert.Equal(report.ReportId, group.LastReportId);
        Assert.Equal("sample.storm", group.PluginId);
    }

    [Fact]
    public void CancellationAndExpectedErrorsAreNotReported()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        var cancellation = reporter.Report(new OperationCanceledException(), "Query");
        var expected = reporter.Report(
            new InvalidOperationException("bad input"),
            new ErrorContext { Source = ErrorSource.Driver, IsExpected = true });

        Assert.Equal("--------", cancellation);
        Assert.Equal("--------", expected);
        Assert.Empty(sink.Reports);
        Assert.Empty(reporter.Groups());
    }

    [Fact]
    public void SinkFailureDoesNotBreakReportingOrOtherSinks()
    {
        var capture = new CaptureSink();
        var reporter = new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            [new ThrowingSink(), capture]);

        var reportId = reporter.Report(new InvalidOperationException("sink failure"), "App");
        reporter.Flush();

        Assert.NotEqual("--------", reportId);
        Assert.Single(capture.Reports);
        Assert.Equal(reportId, capture.Reports[0].ReportId);
    }

    [Fact]
    public void SinkFailureIsLoggedAsFallback()
    {
        var logger = new CaptureLogger();
        var reporter = new ErrorReporter(logger, [new ThrowingSink()]);

        reporter.Report(new InvalidOperationException("fallback"), "App");

        Assert.Contains(logger.Messages, message => message.Contains("Sink", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CorrelationIdFlowsThroughAsyncCalls()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        using (reporter.BeginCorrelation("query-42"))
        {
            await Task.Yield();
            reporter.Report(new InvalidOperationException("alpha"), "Query");
        }

        reporter.Report(new InvalidOperationException("beta"), "Query");

        Assert.Equal(2, sink.Reports.Count);
        Assert.Equal("query-42", sink.Reports[0].CorrelationId);
        Assert.Null(sink.Reports[1].CorrelationId);
    }

    [Fact]
    public void ContextCorrelationOverridesAmbientScope()
    {
        var sink = new CaptureSink();
        var reporter = CreateReporter(sink);

        using (reporter.BeginCorrelation("ambient"))
        {
            reporter.Report(
                new InvalidOperationException("explicit"),
                new ErrorContext { Source = ErrorSource.Host, CorrelationId = "explicit-id" });
        }

        Assert.Equal("explicit-id", Assert.Single(sink.Reports).CorrelationId);
    }

    [Fact]
    public void MemoryIsBoundedForGroupsAndRecentReports()
    {
        var sink = new CaptureSink();
        var reporter = new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            [sink],
            new ErrorReporterOptions { MaxGroups = 10, RecentCapacity = 5, DedupeWindow = TimeSpan.Zero });

        for (var index = 0; index < 20; index++)
        {
            reporter.Report(new InvalidOperationException(((char)('a' + index)).ToString()), "App");
        }

        Assert.Equal(5, reporter.Recent(100).Count);
        Assert.Equal(10, reporter.Groups(100).Count);
    }

    [Fact]
    public void ReportDoesNotPinExceptionOrItsData()
    {
        var reporter = CreateReporter(new CaptureSink());
        var weak = CaptureAndRelease(reporter);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(weak.IsAlive);
    }

    [Fact]
    public void RedactedReportReachesFileSink()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "errors.jsonl");
            using var sink = new JsonLinesErrorSink(path);
            sink.Write(CreateReport(
                "abc12345",
                "password=hunter2; Server=db.internal",
                @"at App.Run() in C:\Users\alice\secret.cs:line 12"));
            sink.Flush();

            var content = ReadShared(path);
            Assert.Contains("abc12345", content, StringComparison.Ordinal);
            Assert.DoesNotContain("hunter2", content, StringComparison.Ordinal);
            Assert.DoesNotContain("alice", content, StringComparison.Ordinal);
            Assert.Contains("password=***", content, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FileSinkRotatesAndKeepsBoundedFiles()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "errors.jsonl");
            using var sink = new JsonLinesErrorSink(path, maxBytes: 1024, retainedFiles: 2);
            for (var index = 0; index < 30; index++)
            {
                sink.Write(CreateReport(index.ToString("D8"), new string('x', 200)));
            }
            sink.Flush();

            var files = Directory.GetFiles(directory, "errors.jsonl*");
            Assert.True(files.Length <= 3, $"轮转文件数应受限，实际 {files.Length}");
            Assert.Contains(files, file => file.EndsWith(".1", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FileSinkFailureNeverThrows()
    {
        var directory = CreateTempDirectory();
        try
        {
            using var sink = new JsonLinesErrorSink(directory);
            sink.Write(CreateReport("deadbeef", "cannot write"));
            sink.Flush();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static ErrorReporter CreateReporter(IErrorSink sink) =>
        new(NullLogger<ErrorReporter>.Instance, [sink]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CaptureAndRelease(ErrorReporter reporter)
    {
        var sentinel = new object();
        var exception = new InvalidOperationException("pin check");
        exception.Data["sentinel"] = sentinel;
        reporter.Report(exception, "Plugin");
        return new WeakReference(sentinel);
    }

    private static ErrorReport CreateReport(string reportId, string message, string? stackTrace = null) =>
        new(
            reportId,
            "v1:test",
            ErrorSource.Application,
            ErrorSeverity.Error,
            "System.Exception",
            message,
            stackTrace,
            "Test",
            null,
            null,
            null,
            "Test",
            null,
            DateTimeOffset.UtcNow,
            0,
            null);

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "lp-diagnostics-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed class CaptureSink : IErrorSink
    {
        private readonly ConcurrentQueue<ErrorReport> _reports = new();

        public IReadOnlyList<ErrorReport> Reports => _reports.ToArray();

        public void Write(ErrorReport report) => _reports.Enqueue(report);

        public void Flush()
        {
        }
    }

    private sealed class ThrowingSink : IErrorSink
    {
        public void Write(ErrorReport report) => throw new IOException("disk full");

        public void Flush() => throw new IOException("flush failed");
    }

    private sealed class CaptureLogger : ILogger<ErrorReporter>
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyList<string> Messages => _messages.ToArray();

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            _messages.Enqueue(formatter(state, exception));
    }
}
