using System.Data.Common;
using LinqCode.Abstractions.Connections;
using LinqCode.App.Reporting;
using LinqCode.Diagnostics.ErrorReporting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.App.Tests;

public sealed class ConnectionErrorReportingTests
{
    [Fact]
    public void UnexpectedFailureCarriesDriverIdAndRedactsConnectionSecrets()
    {
        var sink = new RecordingSink();
        using var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        var factory = new ReportingConnectionFactory(
            new ThrowingFactory(new ConnectionProbeException(
                "connect failed: Password=hunter2; User ID=alice; Server=db.internal")),
            reporter);

        var exception = Assert.Throws<ConnectionProbeException>(() => factory.Create(Connection()));

        var reportId = Assert.IsType<string>(exception.Data["ReportId"]);
        var report = Assert.Single(sink.Reports);
        Assert.Equal(reportId, report.ReportId);
        Assert.Equal(ErrorSource.Driver, report.Source);
        Assert.Equal(ErrorSeverity.Error, report.Severity);
        Assert.Equal("lp.efcore.sqlite", report.DriverId);
        Assert.Equal("ConnectionFactory", report.ComponentId);
        Assert.Contains("***", report.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", report.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("alice", report.Message, StringComparison.Ordinal);
        Assert.NotNull(reporter.Find(reportId));
    }

    [Fact]
    public void ExpectedConnectionFailureIsNotReported()
    {
        var sink = new RecordingSink();
        using var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [sink]);
        var factory = new ReportingConnectionFactory(
            new ThrowingFactory(new ConnectionProbeDbException("invalid password")),
            reporter);

        var exception = Assert.Throws<ConnectionProbeDbException>(() => factory.Create(Connection()));

        Assert.Null(exception.Data["ReportId"]);
        Assert.Empty(sink.Reports);
        Assert.Empty(reporter.Recent());
    }

    private static QueryConnection Connection() => new()
    {
        Name = "sample",
        DriverId = "lp.efcore.sqlite",
        ConnectionString = "Data Source=sample.db;Password=hunter2",
    };

    private sealed class ThrowingFactory(Exception error) : IQueryConnectionFactory
    {
        public DbConnection Create(QueryConnection connection) => throw error;
    }

    private sealed class ConnectionProbeException(string message) : Exception(message);

    private sealed class ConnectionProbeDbException(string message) : DbException(message);

    private sealed class RecordingSink : IErrorSink
    {
        private readonly List<ErrorReport> _reports = [];

        public IReadOnlyList<ErrorReport> Reports => _reports;

        public void Write(ErrorReport report) => _reports.Add(report);

        public void Flush()
        {
        }
    }
}
