using System.Text;
using Lp.Cli.ArgParsing;
using Lp.Cli.Runner;
using Lp.Diagnostics.ErrorReporting;
using Lp.Diagnostics.ErrorReporting.Sinks;
using Lp.Diagnostics.Logging;
using Lp.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace Lp.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args.Length == 0)
        {
            Console.Out.WriteLine(ArgParser.UsageText);
            return ExitCodes.Usage;
        }

        var parsed = ArgParser.Parse(args);
        if (parsed.ShowHelp)
        {
            Console.Out.WriteLine(ArgParser.UsageText);
            return ExitCodes.Success;
        }

        if (parsed.Error is { } error)
        {
            Console.Error.WriteLine(error);
            Console.Error.WriteLine("使用 -help 查看用法。");
            return ExitCodes.Usage;
        }

        // CLI 也要留下异常现场：控制台关掉后只剩这份日志能查。
        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lp", "Logs");
        using var loggerFactory = LoggerFactory.Create(builder => builder
            .SetMinimumLevel(LogLevel.Information)
            .AddProvider(new RedactingLoggerProvider(
                new JsonLinesFileLoggerProvider(Path.Combine(logDirectory, "cli.log")))));
        using var reporter = new ErrorReporter(
            loggerFactory.CreateLogger<ErrorReporter>(),
            [
                new JsonLinesErrorSink(
                    Path.Combine(logDirectory, "cli-errors.jsonl"),
                    loggerFactory.CreateLogger<JsonLinesErrorSink>()),
            ]);
        CrashGuard.Install(reporter, loggerFactory.CreateLogger("Crash"));

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += onCancel;

        try
        {
            using var app = LprunApp.CreateDefault();
            return await app.RunAsync(parsed.Args!, Console.Out, Console.Error, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            var reportId = reporter.Report(ex, new ErrorContext
            {
                Source = ErrorSource.Cli,
                ComponentId = "Cli",
                Operation = "Run",
            });
            await Console.Error.WriteLineAsync($"内部错误（Report: {reportId}）。日志：{logDirectory}");
            return ExitCodes.Failure;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }
}
