using Microsoft.Extensions.Logging;

namespace LinqCode.Diagnostics.ErrorReporting;

/// <summary>进程级兜底：AppDomain、未观察 Task、退出前刷新。UI 线程兜底由 App 安装。</summary>
public static class CrashGuard
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(2);

    public static void Install(IErrorReporter reporter, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(logger);

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                reporter.Report(exception, new ErrorContext
                {
                    Source = ErrorSource.Application,
                    Severity = ErrorSeverity.Fatal,
                    ComponentId = "AppDomain",
                    Operation = "UnhandledException",
                });
            }
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            reporter.Report(e.Exception, new ErrorContext
            {
                Source = ErrorSource.Application,
                ComponentId = "Task",
                Operation = "UnobservedTaskException",
            });
            e.SetObserved();
        };

        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Task.Run(reporter.Flush).Wait(FlushTimeout);
            }
            catch (AggregateException exception)
            {
                logger.LogWarning(exception, "退出前刷新错误报告失败");
            }

            logger.LogInformation("进程退出");
        };
    }
}
