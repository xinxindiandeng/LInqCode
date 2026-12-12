using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Diagnostics.Redaction;
using LinqCode.Runtime.Controls;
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
        Func<System.Data.Common.DbConnection>? connectionFactory = null,
        IReadOnlyList<string>? arguments = null)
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
                    arguments,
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
        IReadOnlyList<string>? arguments,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var writer = new ResultsWriter(queryId, emit, formatOptions);
        var previousWriter = ResultsWriter.Current;
        var previousOut = Console.Out;
        var previousError = Console.Error;
        AssemblyLoadContext? loadContext = null;

        ResultsWriter.Current = writer;
        ScriptDispatcher.Current = writer.Dispatcher;
        ScriptSessions.Register(writer.Dispatcher);
        // 脚本参数也走执行上下文：Program 模式从 Main(string[]) 拿，语句/表达式模式
        // 只能从 Util.CommandLineArgs 拿 —— 两条路读的必须是同一份。
        var previousArguments = LinqCode.Runtime.Script.ScriptArguments.Current;
        LinqCode.Runtime.Script.ScriptArguments.Current = arguments is null ? [] : [.. arguments];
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
            var value = Invoke(assembly, query, arguments);
            value = await AwaitIfNeededAsync(value).ConfigureAwait(false);

            // 脚本入口在代码内已经通过 ScriptDump 输出表达式结果，
            // 入口类型为空的查询不再由宿主重复输出一次。
            if (query.AutoDumpResult && query.EntryTypeName is not null)
            {
                writer.WriteObject(value);
            }

            // 交互保活：结果区里还有活着的处理器（或脚本显式 KeepRunning）时，
            // 查询不结束 —— 控件事件要靠这条仍在运行的会话回到脚本。
            // 这里的 await 会一直挂到用户按停止、或所有处理器都被 Detach。
            await WaitForInteractionAsync(writer, cancellationToken).ConfigureAwait(false);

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
            LinqCode.Runtime.Script.ScriptArguments.Current = previousArguments;
            ResultsWriter.Current = previousWriter;
            ScriptDispatcher.Current = null;
            ScriptSessions.Unregister(queryId);
            writer.Dispatcher.Dispose();
            loadContext?.Unload();
        }
    }

    /// <summary>
    /// 脚本跑完之后，如果结果区还有活着的交互控件，就在这里等 —— 等到取消或全部收线。
    /// </summary>
    /// <remarks>
    /// 【为什么不返回让宿主持有会话】事件处理器是脚本程序集里的 lambda，
    /// <c>RunCoreAsync</c> 一返回就会 <c>Unload</c> 掉那个 <c>AssemblyLoadContext</c>，
    /// 之后再调用处理器会抛 <see cref="ObjectDisposedException"/>（或直接崩进程）。
    /// 把「等」放在这里，程序集的生命周期与「还能不能点」自然对齐，不需要额外的引用计数。
    /// <para>
    /// 【没人能投事件就不等】保活的正当理由是「用户可能点一下」。没有结果区时（CLI、批处理，
    /// 以及还没有结果页的 Arc）这个前提根本不成立，等下去只会等一个永远不会来的点击：
    /// 实测 <c>lprun</c> 跑一句 <c>new Button("点我", b =&gt; …).Dump()</c> 会挂到 30 秒超时被杀、
    /// exit=124，而且不给任何提示。判据取「有没有结果区接管命令通道」——
    /// 界面在运行前登记它，CLI 从不登记（见 <see cref="ScriptSessions.HasCommandHost"/>）。
    /// </para>
    /// <para>
    /// 【代价】等待期间 <c>ConsoleGate</c> 仍被本查询持有（它就是这段 try 的外层），
    /// 因此同一进程内不会有第二个查询并发起跑。这与「一次只跑一个查询」的现状一致，
    /// 但确实是一处刻意保留的串行化，写在这里以免以后被当成 bug 改坏。
    /// </para>
    /// </remarks>
    private static async Task WaitForInteractionAsync(ResultsWriter writer, CancellationToken cancellationToken)
    {
        var dispatcher = writer.Dispatcher;
        if (!dispatcher.WantsKeepAlive)
        {
            return;
        }

        if (!ScriptSessions.HasCommandHost(writer.QueryId))
        {
            // 静默收尾而不是报错：控件画出来了、脚本跑完了，这是「没有交互能力」而不是失败。
            // 参考实现在 lprun 下也是同样的行为（脚本直接结束）。
            Debug.WriteLine(
                $"查询 {writer.QueryId} 有 {dispatcher.HandlerCount} 个交互控件，但当前宿主没有结果区：不保活。");
            return;
        }

        await dispatcher.WaitAsync(cancellationToken).ConfigureAwait(false);

        // WaitAsync 对「被取消」是静默返回的（正常收尾与用户取消共用一个出口）。
        // 用户取消必须在这里显式抛出去，否则查询会从「取消」变成「完成」——
        // 界面上就是「点了停止、状态却是绿的」。
        cancellationToken.ThrowIfCancellationRequested();
    }
}
