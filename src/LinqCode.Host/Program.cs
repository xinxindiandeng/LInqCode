using System.IO.Pipes;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Diagnostics.ErrorReporting.Sinks;
using LinqCode.Diagnostics.Logging;
using LinqCode.Drivers.EFCore;
using LinqCode.Host.Inspection;
using LinqCode.Protocol.Rpc;
using Microsoft.Extensions.Logging;

namespace LinqCode.Host;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        // 品牌改名：宿主通常被父进程拉起，这里再兜底迁移一次，保证缓存路径一致。
        Core.Storage.AppDataMigration.EnsureMigrated();

        if (args.Length > 0 && string.Equals(args[0], "--inspect", StringComparison.OrdinalIgnoreCase))
        {
            return await InspectionCommand.RunAsync().ConfigureAwait(false);
        }

        if (args.Length > 1 && string.Equals(args[0], "--debug-run", StringComparison.OrdinalIgnoreCase))
        {
            return await DebugRunCommand.RunAsync(args[1]).ConfigureAwait(false);
        }

        var pipeName = ReadPipeName(args);
        if (pipeName is null)
        {
            await Console.Error.WriteLineAsync("用法：LinqCode.Host --pipe <pipeName> --token <token> | --inspect | --debug-run <request.json>").ConfigureAwait(false);
            return 2;
        }

        var logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinqCode", "Logs");
        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Debug);
            builder.AddProvider(new JsonLinesFileLoggerProvider(
                Path.Combine(logDirectory, $"host-{Environment.ProcessId}.log")));
        });

        var logger = loggerFactory.CreateLogger("LinqCode.Host");
        // 宿主是被父进程拉起的独立进程，崩溃时父进程只看得到连接断开；兜底日志要留在宿主自己的文件里。
        using var reporter = new ErrorReporter(
            loggerFactory.CreateLogger<ErrorReporter>(),
            [
                new JsonLinesErrorSink(
                    Path.Combine(logDirectory, $"host-{Environment.ProcessId}-errors.jsonl"),
                    loggerFactory.CreateLogger<JsonLinesErrorSink>()),
            ]);
        CrashGuard.Install(reporter, logger);
        logger.LogInformation("宿主启动 Pid={Pid} Pipe={Pipe}", Environment.ProcessId, pipeName);

        using var server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        using var connectTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await server.WaitForConnectionAsync(connectTimeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            logger.LogError("等待客户端连接超时");
            return 3;
        }

        var hostRpc = new HostRpc(
            loggerFactory.CreateLogger<HostRpc>(),
            EfCoreDrivers.CreateConnectionFactory(),
            ReadOption(args, "--compile-root"),
            ReadOption(args, "--token"));
        using var rpc = RpcConnection.CreateRpc(server, hostRpc);
        hostRpc.Attach(rpc);
        rpc.StartListening();

        logger.LogInformation("RPC 已就绪");
        var completed = await Task.WhenAny(hostRpc.ShutdownRequested, rpc.Completion).ConfigureAwait(false);

        // WhenAny 只返回先完成的任务，另一个若以异常结束将成为未观察异常；
        // 客户端崩溃时宿主常表现为 RPC Completion fault，必须留下日志与错误记录。
        await ObserveCompletionAsync(hostRpc.ShutdownRequested, "关闭请求", logger).ConfigureAwait(false);
        await ObserveCompletionAsync(rpc.Completion, "RPC 连接", logger).ConfigureAwait(false);
        logger.LogInformation("宿主退出，先完成任务：{Kind}",
            ReferenceEquals(completed, rpc.Completion) ? "RPC连接" : "关闭请求");
        return 0;
    }

    private static async Task ObserveCompletionAsync(Task task, string name, ILogger logger)
    {
        if (!task.IsCompleted)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // 正常关闭路径，不算异常。
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "宿主 {Name} 异常结束", name);
        }
    }

    private static string? ReadPipeName(string[] args) => ReadOption(args, "--pipe");

    private static string? ReadOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
