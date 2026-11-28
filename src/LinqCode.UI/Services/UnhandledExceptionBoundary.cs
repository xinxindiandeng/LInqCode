using LinqCode.Diagnostics.ErrorReporting;

namespace LinqCode.UI.Services;

/// <summary>UI 线程兜底：上报异常并生成带 ReportId 的提示文本，调用方负责把事件标记为已处理。</summary>
public static class UnhandledExceptionBoundary
{
    public static string Report(IErrorReporter? reporter, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var reportId = reporter?.Report(exception, new ErrorContext
        {
            Source = ErrorSource.Application,
            Severity = ErrorSeverity.Error,
            ComponentId = "Dispatcher",
            Operation = "DispatcherUnhandledException",
        }) ?? "--------";

        return $"{exception.Message}\n\nReport: {reportId}";
    }
}
