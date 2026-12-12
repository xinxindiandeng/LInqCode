using System.Text;
using LinqCode.Cli.ArgParsing;
using LinqCode.Cli.Runner;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Diagnostics.ErrorReporting.Sinks;
using LinqCode.Diagnostics.Logging;
using LinqCode.Diagnostics.Redaction;
using Microsoft.Extensions.Logging;

namespace LinqCode.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        // 声明「这个宿主能从控制台读一行」：脚本里的 Util.ReadLine 靠它决定
        // 是走标准输入，还是像 GUI 那样返回空串（没有输入源时不该挂起）。
        Runtime.Script.ScriptInput.ConsoleAvailable = true;

        // 品牌改名：迁移旧的 %APPDATA%\Lp、%LOCALAPPDATA%\Lp 数据目录。
        Core.Storage.AppDataMigration.EnsureMigrated();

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
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinqCode", "Logs");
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
            using var app = LprunApp.CreateDefault(loggerFactory);
            return await app.RunAsync(parsed.Args!, Console.Out, Console.Error, cancellation.Token).ConfigureAwait(false);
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
            await Console.Error.WriteLineAsync($"内部错误（Report: {reportId}）。日志：{logDirectory}").ConfigureAwait(false);
            return ExitCodes.Failure;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }
}
