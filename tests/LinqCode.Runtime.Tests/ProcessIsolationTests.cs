using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Protocol;
using LinqCode.Protocol.Messages;
using LinqCode.Protocol.Rpc;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class ProcessIsolationTests
{
    [HostIntegrationFact]
    public async Task ProcessSessionRunsQueryAndRebuildsAfterHostCrash()
    {
        var hostPath = HostPaths.Executable!;
        var cache = Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N"));
        var compiler = new RoslynQueryCompiler(cacheRoot: cache);
        var options = new ExecutionOptions
        {
            UseProcessIsolation = true,
            HostPath = hostPath,
            SoftCancelMs = 2_000,
            HardCancelMs = 5_000,
            WorkingDirectory = Path.GetTempPath(),
            CompileCacheRoot = cache,
        };

        var errorSink = new CaptureErrorSink();
        var reporter = new ErrorReporter(NullLogger<ErrorReporter>.Instance, [errorSink]);
        await using var session = new ProcessQuerySession(options, reporter: reporter);
        await session.StartAsync(CancellationToken.None);

        var sink = new CollectingSink();
        var summary = await session.ExecuteAsync(
            "ok",
            await CompileAsync(compiler, "1 + 1"),
            sink,
            CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, summary.Status);
        Assert.Contains(sink.Chunks, chunk => chunk.Text?.Contains('2') == true || chunk.Html?.Contains('2') == true);

        var crashSink = new CollectingSink();
        var crashed = await session.ExecuteAsync(
            "crash",
            await CompileAsync(compiler, "Environment.Exit(3);"),
            crashSink,
            CancellationToken.None);

        Assert.Equal(QueryStatus.Failed, crashed.Status);

        var errorChunk = Assert.Single(crashSink.Chunks, chunk => chunk.Error is not null);
        var reportId = errorChunk.Error!.ReportId;
        Assert.False(string.IsNullOrEmpty(reportId));
        var report = reporter.Find(reportId!);
        Assert.NotNull(report);
        Assert.Equal(ErrorSource.Host, report.Source);
        Assert.Equal("ProcessQuerySession", report.ComponentId);
        Assert.Equal("crash", report.Operation);
        Assert.Single(errorSink.Reports);

        var recoveredSink = new CollectingSink();
        var recovered = await session.ExecuteAsync(
            "recovered",
            await CompileAsync(compiler, "\"recovered-ok\""),
            recoveredSink,
            CancellationToken.None);

        Assert.Equal(QueryStatus.Completed, recovered.Status);
        // 图形界面的进程会话不再生成纯文本，表达式结果只看 Html。
        Assert.Contains(recoveredSink.Chunks, chunk => (chunk.Text ?? chunk.Html)?.Contains("recovered-ok", StringComparison.Ordinal) == true);

        // 脚本参数必须跨宿主进程送到入口：只在本进程拼好了 request.Args 不算数。
        var argsSink = new CollectingSink();
        var argsRun = await session.ExecuteAsync(
            "args",
            await CompileAsync(
                compiler,
                "<Query Kind=\"Program\" />\nstatic void Main(string[] args)\n{\n    Console.WriteLine(\"argv=\" + string.Join(\"|\", args));\n}"),
            argsSink,
            CancellationToken.None,
            arguments: new[] { "host-arg" });
        Assert.Equal(QueryStatus.Completed, argsRun.Status);
        Assert.Contains(argsSink.Chunks, chunk => (chunk.Text ?? chunk.Html)?.Contains("argv=host-arg", StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// 握手口令必须在宿主侧真正校验：同一个管道上拿错口令进来要被拒，带上正确口令才放行。
    /// </summary>
    /// <remarks>
    /// 这里绕过 <see cref="ProcessQuerySession"/> 直接说协议——会话内部自己生成口令再自己用，
    /// 永远构造不出不匹配的场景，只有直连管道才测得到宿主的校验分支。
    /// </remarks>
    [HostIntegrationFact]
    public async Task HostRejectsHandshakeWithWrongToken()
    {
        var pipeName = ProtocolConstants.PipePrefix + Guid.NewGuid().ToString("N");
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        using var host = StartHost(HostPaths.Executable!, pipeName, token);

        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(15_000, CancellationToken.None);

        using var rpc = RpcConnection.CreateRpc(pipe);
        var proxy = rpc.Attach<IHostRpc>();
        rpc.StartListening();

        var rejected = await proxy.HelloAsync(
            new HelloRequest(ProtocolConstants.CurrentVersion, "0.1.0", Array.Empty<string>(), "wrong-token"),
            CancellationToken.None);
        Assert.False(rejected.Accepted);
        Assert.Contains("令牌", rejected.Reason);

        var accepted = await proxy.HelloAsync(
            new HelloRequest(ProtocolConstants.CurrentVersion, "0.1.0", Array.Empty<string>(), token),
            CancellationToken.None);
        Assert.True(accepted.Accepted);
        Assert.Null(accepted.Reason);
    }

    /// <summary>
    /// 软取消打不断（脚本 <c>Thread.Sleep</c> 不看取消令牌）时必须硬取消：杀宿主、结果算「已取消」、
    /// 且不得自动重跑——重跑等于把副作用脚本执行两次。
    /// </summary>
    [HostIntegrationFact]
    public async Task SoftCancelFailureKillsHostWithoutRerunningScript()
    {
        var cache = Path.Combine(Path.GetTempPath(), "lp-tests", Guid.NewGuid().ToString("N"));
        var compiler = new RoslynQueryCompiler(cacheRoot: cache);
        var options = new ExecutionOptions
        {
            UseProcessIsolation = true,
            HostPath = HostPaths.Executable,
            SoftCancelMs = 200,
            HardCancelMs = 500,
            WorkingDirectory = Path.GetTempPath(),
            CompileCacheRoot = cache,
        };

        await using var session = new ProcessQuerySession(options, reporter: new ErrorReporter(
            NullLogger<ErrorReporter>.Instance,
            Array.Empty<IErrorSink>()));
        await session.StartAsync(CancellationToken.None);

        // 脚本先落一个标记再睡满一分钟：标记行数就是「跑了几遍」的证据。
        var marker = Path.Combine(cache, "hang-marker.txt");
        var hang = await CompileAsync(
            compiler,
            $"System.IO.File.AppendAllText(@\"{marker}\", \"run\\n\");\nSystem.Threading.Thread.Sleep(60000);");

        using var runCts = new CancellationTokenSource();
        var run = session.ExecuteAsync("hang", hang, new CollectingSink(), runCts.Token);

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!File.Exists(marker) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        Assert.True(File.Exists(marker), "脚本没有在宿主里跑起来");

        var stopwatch = Stopwatch.StartNew();
        runCts.Cancel();
        await session.CancelAsync(CancellationToken.None);
        var summary = await run.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(QueryStatus.Cancelled, summary.Status);
        // 睡 60 秒的脚本只可能被硬取消结束：超时窗口远小于睡眠时长。
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(20), $"取消耗时 {stopwatch.Elapsed}");
        Assert.Equal(["run"], File.ReadAllLines(marker));

        // 宿主被杀后会话要能重建，不能因为一次硬取消就永久瘫痪。
        var recoveredSink = new CollectingSink();
        var recovered = await session.ExecuteAsync(
            "recovered",
            await CompileAsync(compiler, "6 * 7"),
            recoveredSink,
            CancellationToken.None);
        Assert.Equal(QueryStatus.Completed, recovered.Status);
        Assert.Contains(recoveredSink.Chunks, chunk => (chunk.Text ?? chunk.Html)?.Contains("42", StringComparison.Ordinal) == true);
    }

    private static Process StartHost(string hostPath, string pipeName, string token)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = hostPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        startInfo.ArgumentList.Add("--pipe");
        startInfo.ArgumentList.Add(pipeName);
        startInfo.ArgumentList.Add("--token");
        startInfo.ArgumentList.Add(token);

        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动查询宿主。");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private static async Task<CompiledQuery> CompileAsync(RoslynQueryCompiler compiler, string code)
    {
        var result = await compiler.CompileAsync(
            QueryDocument.Parse(code),
            new CompileOptions { QueryDirectory = Path.GetTempPath() },
            CancellationToken.None);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));
        return result.Query!;
    }

    private sealed class CaptureErrorSink : IErrorSink
    {
        private readonly ConcurrentQueue<ErrorReport> _reports = new();

        public IReadOnlyList<ErrorReport> Reports => _reports.ToArray();

        public void Write(ErrorReport report) => _reports.Enqueue(report);

        public void Flush()
        {
        }
    }

    private sealed class CollectingSink : IResultSink
    {
        public List<ResultChunk> Chunks { get; } = [];

        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken)
        {
            Chunks.Add(chunk);
            return Task.CompletedTask;
        }

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
