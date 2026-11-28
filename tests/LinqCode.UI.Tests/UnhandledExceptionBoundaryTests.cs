using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.UI.Services;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class UnhandledExceptionBoundaryTests
{
    [Fact]
    public void DispatcherFailureIsReportedAsApplicationAndMessageCarriesReportId()
    {
        var reporter = new RecordingReporter("abc12345");

        var message = UnhandledExceptionBoundary.Report(reporter, new InvalidOperationException("boom"));

        Assert.NotNull(reporter.Context);
        Assert.Equal(ErrorSource.Application, reporter.Context!.Source);
        Assert.Equal("Dispatcher", reporter.Context.ComponentId);
        Assert.Equal("DispatcherUnhandledException", reporter.Context.Operation);
        Assert.Contains("Report: abc12345", message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingReporterStillProducesMessageWithPlaceholder()
    {
        var message = UnhandledExceptionBoundary.Report(null, new InvalidOperationException("boom"));

        Assert.Contains("Report: --------", message, StringComparison.Ordinal);
    }

    private sealed class RecordingReporter(string reportId) : IErrorReporter
    {
        private bool _reported;

        public string? LastReportId => _reported ? reportId : null;

        public ErrorContext? Context { get; private set; }

        public string Report(Exception exception, string source) =>
            Report(exception, new ErrorContext { ComponentId = source });

        public string Report(Exception exception, ErrorContext context)
        {
            Context = context;
            _reported = true;
            return reportId;
        }

        public void Flush()
        {
        }
    }
}
