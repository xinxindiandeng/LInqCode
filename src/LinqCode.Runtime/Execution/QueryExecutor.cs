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
public static class QueryExecutor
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

    private static object? Invoke(Assembly assembly, CompiledQuery query)
    {
        if (query.IsProgram || query.EntryTypeName is null)
        {
            var entryPoint = assembly.EntryPoint
                ?? throw new InvalidOperationException("程序集没有入口点。");
            var parameters = entryPoint.GetParameters();
            var args = parameters.Length == 0 ? null : new object?[] { Array.Empty<string>() };
            return entryPoint.Invoke(null, args);
        }

        var typeName = query.EntryTypeName ?? throw new InvalidOperationException("编译产物缺少入口类型。");
        var methodName = query.EntryMethodName ?? "Run";
        var type = assembly.GetType(typeName, throwOnError: true)!;
        var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static)
            ?? throw new MissingMethodException(typeName, methodName);
        return method.Invoke(null, null);
    }

    private static async Task<object?> AwaitIfNeededAsync(object? value)
    {
        if (value is Task task)
        {
            await task.ConfigureAwait(false);
            return task.GetType().GetProperty("Result")?.GetValue(task);
        }

        // ValueTask<T> 是结构体，装箱后不是 Task；只能按泛型定义识别，AsTask 后才能取到结果。
        if (value is not null && value.GetType().IsGenericType
            && value.GetType().GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            var boxedTask = (Task)value.GetType().GetMethod(nameof(ValueTask<int>.AsTask))!.Invoke(value, null)!;
            await boxedTask.ConfigureAwait(false);
            return boxedTask.GetType().GetProperty("Result")?.GetValue(boxedTask);
        }

        if (value is ValueTask valueTask)
        {
            await valueTask.ConfigureAwait(false);
        }

        return value;
    }

    /// <summary>查询 ALC 的解析顺序：宿主已加载程序集 → 查询引用路径 → 宿主 deps.json。</summary>
    private sealed class QueryReferenceResolver
    {
        private readonly Dictionary<string, string> _paths;

        /// <summary>
        /// 宿主 Default ALC 里的「简单名 → 程序集」备忘。
        /// Resolve 对每个未命中的依赖都会被调一次，裸扫 <c>Default.Assemblies</c>（数百项）
        /// 再逐个 <c>GetName()</c> 是 O(n·m)；这里把已经找到的结果记住，热路径退化为一次字典查找。
        /// 未命中时仍然扫一遍再补进字典——Default 之后才加载的程序集照样能命中。
        /// </summary>
        private readonly ConcurrentDictionary<string, Assembly> _hostAssemblies =
            new(StringComparer.OrdinalIgnoreCase);

        public QueryReferenceResolver(IReadOnlyList<string> referencePaths)
        {
            _paths = new Dictionary<string, string>(referencePaths.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var path in referencePaths)
            {
                if (!File.Exists(path)
                    || !(string.Equals(Path.GetExtension(path), ".dll", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var name = TryGetAssemblyName(path);
                if (name is not null)
                {
                    _paths.TryAdd(name, path);
                }
            }
        }

        public Assembly? Resolve(AssemblyLoadContext context, AssemblyName name)
        {
            if (name.Name is { } simpleName && _hostAssemblies.TryGetValue(simpleName, out var cached))
            {
                return cached;
            }

            foreach (var assembly in AssemblyLoadContext.Default.Assemblies)
            {
                if (string.Equals(assembly.GetName().Name, name.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (name.Name is { } hostName)
                    {
                        _hostAssemblies[hostName] = assembly;
                    }

                    return assembly;
                }
            }

            if (name.Name is { } hostLookup && _paths.TryGetValue(hostLookup, out var path))
            {
                try
                {
                    return context.LoadFromAssemblyPath(path);
                }
                catch (FileLoadException)
                {
                    // 同路径已被并发加载时由再次解析处理。
                }
                catch (BadImageFormatException)
                {
                    // 同名原生库不能作为托管依赖。
                }
            }

            // 还没加载过的宿主依赖（EF Core 这类随应用分发的包）按 deps.json 从程序目录补加载。
            try
            {
                var loaded = AssemblyLoadContext.Default.LoadFromAssemblyName(name);
                if (name.Name is { } loadedName)
                {
                    _hostAssemblies[loadedName] = loaded;
                }

                return loaded;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
        }

        private static string? TryGetAssemblyName(string path)
        {
            try
            {
                return AssemblyName.GetAssemblyName(path).Name;
            }
            catch (Exception ex) when (ex is IOException or BadImageFormatException or FileLoadException)
            {
                return null;
            }
        }
    }

    private static Exception Unwrap(Exception exception)
    {
        while (exception is TargetInvocationException { InnerException: { } inner })
        {
            exception = inner;
        }

        return exception;
    }
}
