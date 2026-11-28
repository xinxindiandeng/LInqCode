using System.Data.Common;
using System.IO;
using LinqCode.Abstractions.Connections;
using LinqCode.Diagnostics.ErrorReporting;

namespace LinqCode.App.Reporting;

/// <summary>驱动边界：只上报非用户配置类异常，连接串和密码不进入报告。</summary>
internal sealed class ReportingConnectionFactory : IQueryConnectionFactory
{
    private readonly IQueryConnectionFactory _inner;
    private readonly IErrorReporter _reporter;

    public ReportingConnectionFactory(IQueryConnectionFactory inner, IErrorReporter reporter)
    {
        _inner = inner;
        _reporter = reporter;
    }

    public DbConnection Create(QueryConnection connection)
    {
        try
        {
            return _inner.Create(connection);
        }
        catch (Exception exception) when (ShouldReport(exception))
        {
            var reportId = _reporter.Report(exception, new ErrorContext
            {
                Source = ErrorSource.Driver,
                DriverId = connection.DriverId,
                ComponentId = "ConnectionFactory",
                Operation = "Create",
            });
            if (!string.IsNullOrEmpty(reportId) && !string.Equals(reportId, "--------", StringComparison.Ordinal))
            {
                exception.Data["ReportId"] = reportId;
            }

            throw;
        }
    }

    private static bool ShouldReport(Exception exception) =>
        exception is not (
            OperationCanceledException or
            DbException or
            TimeoutException or
            ArgumentException or
            InvalidOperationException or
            NotSupportedException or
            IOException);
}
