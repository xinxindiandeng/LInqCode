using System.Collections.Concurrent;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Execution;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class ProcessIsolationTests
{
    [Fact]
    public async Task ProcessSessionRunsQueryAndRebuildsAfterHostCrash()
    {
        var hostPath = FindHostPath();
        if (hostPath is null)
        {
            return;
        }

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

    /// <summary>
    /// 找 <c>LinqCode.Host</c> 的构建产物。
    /// <para>
    /// 配置目录名不能写死 <c>debug</c>：CI 用 <c>-c Release</c> 构建，写死会让这一行永远落空，
    /// 调用方随即 <c>return</c> —— 一条**静默跳过**的测试比一条红的更容易被当成通过。
    /// Unix 上宿主也没有 <c>.exe</c> 后缀，同样按平台取名字。
    /// </para>
    /// </summary>
    private static string? FindHostPath()
    {
        var helper = OperatingSystem.IsWindows() ? "LinqCode.Host.exe" : "LinqCode.Host";
        var candidate = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..",
            "..",
            "LinqCode.Host",
            ConfigurationName,
            helper));
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>配置目录名（debug / release），从自身输出目录向上取。</summary>
    private static string ConfigurationName
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
                 directory is not null;
                 directory = directory.Parent)
            {
                if (string.Equals(directory.Name, "debug", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(directory.Name, "release", StringComparison.OrdinalIgnoreCase))
                {
                    return directory.Name;
                }
            }

            return "debug";
        }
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
