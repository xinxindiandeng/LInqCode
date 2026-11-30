using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Diagnostics.Redaction;
using LinqCode.Runtime.Results;

namespace LinqCode.Runtime.Execution;

public sealed record QueryRunResult(
    QueryExecutionSummary Summary,
    ErrorPayload? Error,
    object? ReturnValue);

/// <summary>在独立 AssemblyLoadContext 中执行编译产物。GUI 与 CLI 共用。</summary>
public static partial class QueryExecutor
{
    // ponytail: Console 重定向是进程级的，无法真并发；这里串行化整段执行，
    // 上限是同一进程内的查询只能排队（GUI 走进程隔离不受影响）。
    // 升级路径：装一个按 AsyncLocal<ResultsWriter> 分发的 ConsoleTextWriter，不再逐查询 SetOut。
    private static readonly SemaphoreSlim ConsoleGate = new(1, 1);

    public static async Task<QueryRunResult> RunAsync(
        CompiledQuery query,
        string queryId,
        Action<ResultChunk> emit,
        FormatOptions formatOptions,
        CancellationToken cancellationToken,
        Func<System.Data.Common.DbConnection>? connectionFactory = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(emit);

        await ConsoleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // ponytail: 查询体在调用线程上同步起跑，而 Roslyn 脚本入口（含顶层 await 的语句查询）
            // 会在内部对状态机做同步 GetResult；如果此时带着 UI 同步上下文，用户代码里的 await
            // 又把续延捕获回 UI 线程，就构成「UI 线程等查询、查询等 UI 线程」的死锁
            // （示例 03-async 在 Arc 里冻住界面的根因）。这里摘掉同步上下文再起跑：
            // await 续延全部落到线程池，ExecutionContext（含 AsyncLocal 的 ResultsWriter）照常流动。
            // 升级路径：把查询体挪到专职工作线程起跑，从根上与调用线程解耦。
            var previousContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try
            {
                return await RunCoreAsync(
                    query,
                    queryId,
                    emit,
                    formatOptions,
                    connectionFactory,
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
            }
        }
        finally
        {
            ConsoleGate.Release();
        }
    }

    private static async Task<QueryRunResult> RunCoreAsync(
        CompiledQuery query,
        string queryId,
        Action<ResultChunk> emit,
        FormatOptions formatOptions,
        Func<System.Data.Common.DbConnection>? connectionFactory,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var writer = new ResultsWriter(queryId, emit, formatOptions);
        var previousWriter = ResultsWriter.Current;
        var previousOut = Console.Out;
        var previousError = Console.Error;
        AssemblyLoadContext? loadContext = null;

        ResultsWriter.Current = writer;
        Console.SetOut(new ConsoleTextWriter(writer));
        Console.SetError(new ConsoleTextWriter(writer));
        using var databaseScope = Database.Use(connectionFactory);
        using var sqlLogScope = SqlCommandLog.Begin(out var executedSql);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            loadContext = new AssemblyLoadContext("lp-query-" + queryId, isCollectible: true);
            var resolver = new QueryReferenceResolver(query.RuntimeReferencePaths);
            loadContext.Resolving += resolver.Resolve;

            var assembly = loadContext.LoadFromAssemblyPath(query.AssemblyPath);
            var value = Invoke(assembly, query);
            value = await AwaitIfNeededAsync(value).ConfigureAwait(false);

            // 脚本入口在代码内已经通过 ScriptDump 输出表达式结果，
            // 入口类型为空的查询不再由宿主重复输出一次。
            if (query.AutoDumpResult && query.EntryTypeName is not null)
            {
                writer.WriteObject(value);
            }

            stopwatch.Stop();
            return new QueryRunResult(
                new QueryExecutionSummary(QueryStatus.Completed, stopwatch.Elapsed),
                null,
                value);
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            return new QueryRunResult(
                new QueryExecutionSummary(QueryStatus.Cancelled, stopwatch.Elapsed),
                null,
                null);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            var error = Unwrap(ex);
            var payload = new ErrorPayload(
                "HOST.QUERY_FAILED",
                "Error.QueryFailed",
                Redactor.Redact(error.Message),
                Redactor.Redact(error.ToString()),
                error.GetType().FullName);
            writer.WriteError(payload);
            return new QueryRunResult(
                new QueryExecutionSummary(
                    QueryStatus.Failed,
                    stopwatch.Elapsed,
                    Abstractions.Errors.ErrorDescriptor.Create("HOST.QUERY_FAILED", "Error.QueryFailed", error.Message)),
                payload,
                null);
        }
        finally
        {
            if (executedSql.Count > 0)
            {
                lock (executedSql)
                {
                    writer.WriteSql(string.Join(Environment.NewLine + Environment.NewLine, executedSql));
                }
            }

            Console.SetOut(previousOut);
            Console.SetError(previousError);
            ResultsWriter.Current = previousWriter;
            loadContext?.Unload();
        }
    }
}
