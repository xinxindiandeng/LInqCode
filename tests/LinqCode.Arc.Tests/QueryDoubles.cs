using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 功能层契约的测试替身：编译结果 / 会话工厂 / 会话。
/// </summary>
/// <remarks>
/// 抽到一处是因为文档（<c>QueryWorkspaceViewModel</c>）与工作区（<c>ShellViewModel</c>）两套测试都要用；
/// 各写一份的话，将来 <see cref="IQuerySession"/> 加一个方法就得改两遍，还容易只改对一处。
/// </remarks>
internal static class QueryDoubles
{
    public static ExecutionOptions Options => new() { UseProcessIsolation = false };

    public static CompileResult Success(string hash = "ok") => new(
        IsSuccess: true,
        Query: new CompiledQuery(
            hash,
            "query.dll",
            null,
            "LpGenerated.QueryRunner",
            "Run",
            IsProgram: false,
            AutoDumpResult: true,
            Diagnostics: []),
        Diagnostics: [],
        MissingReferences: [],
        Elapsed: TimeSpan.Zero,
        FromCache: false);

    public static CompileResult Failure(params DiagnosticInfo[] diagnostics) => new(
        IsSuccess: false,
        Query: null,
        Diagnostics: diagnostics,
        MissingReferences: [],
        Elapsed: TimeSpan.Zero,
        FromCache: false);

    public static ResultChunk Chunk(
        ResultPayloadKind kind,
        GridPayload? grid = null,
        ErrorPayload? error = null) =>
        new("q", 1, kind, kind.ToString(), "text", null, error, DateTimeOffset.UnixEpoch, grid);
}

internal sealed class StubCompiler(CompileResult result) : IQueryCompiler
{
    public int CompileCount { get; private set; }

    /// <summary>最近一次编译的选项：断言「引用有没有真的送到编译器」用。</summary>
    public CompileOptions? LastOptions { get; private set; }

    public Task<CompileResult> CompileAsync(QueryDocument document, CompileOptions options, CancellationToken cancellationToken)
    {
        CompileCount++;
        LastOptions = options;
        return Task.FromResult(result);
    }
}

/// <summary>还原器桩：只证明引用被交给了编译器，网络与缓存动作一律不实现。</summary>
internal sealed class StubRestorer(params string[] paths) : LinqCode.Abstractions.NuGet.IPackageRestorer
{
    public List<LinqCode.Abstractions.NuGet.PackageRef> Restored { get; } = new();

    public Task<IReadOnlyList<string>> RestoreAsync(
        IReadOnlyList<LinqCode.Abstractions.NuGet.PackageRef> packages,
        CancellationToken cancellationToken)
    {
        Restored.AddRange(packages);
        return Task.FromResult<IReadOnlyList<string>>(paths);
    }

    public Task<IReadOnlyList<LinqCode.Abstractions.NuGet.NuGetPackageInfo>> SearchAsync(
        string query,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<LinqCode.Abstractions.NuGet.NuGetPackageInfo>>([]);

    public Task<IReadOnlyList<string>> GetVersionsAsync(string packageId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<LinqCode.Abstractions.NuGet.PackageRef> DownloadAsync(
        LinqCode.Abstractions.NuGet.PackageRef package,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<bool> RemoveAsync(
        LinqCode.Abstractions.NuGet.PackageRef package,
        CancellationToken cancellationToken) => Task.FromResult(false);

    public IReadOnlyList<LinqCode.Abstractions.NuGet.PackageRef> GetCachedPackages() => [];
}

/// <summary>会话工厂：把每次创建的会话留下来，方便断言「关标签时到底有没有释放」。</summary>
internal sealed class StubSessionFactory(Func<IResultSink, Task> execute) : IQuerySessionFactory
{
    public List<StubSession> Sessions { get; } = new();

    public IQuerySession Create(ExecutionOptions options)
    {
        var session = new StubSession(execute);
        Sessions.Add(session);
        return session;
    }
}

internal sealed class StubSession(Func<IResultSink, Task> execute) : IQuerySession
{
    public string SessionId => "stub";

    public bool IsRunning => false;

    public bool Disposed { get; private set; }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<bool> SendInputAsync(
        string queryId,
        LinqCode.Abstractions.Results.ControlEvent controlEvent,
        CancellationToken cancellationToken) => Task.FromResult(false);

    /// <summary>替身不接反向命令：Arc 的控件目前只有静态渲染，没有结果区脚本。</summary>
    public void AttachCommandHost(IControlCommandHost? host)
    {
    }

    public async Task<QueryExecutionSummary> ExecuteAsync(
        string queryId,
        CompiledQuery query,
        IResultSink sink,
        CancellationToken cancellationToken,
        QueryConnection? connection = null,
        IReadOnlyList<string>? arguments = null)
    {
        await sink.WriteStatusAsync(new QueryStatusInfo(queryId, QueryStatus.Running, null, 0), cancellationToken);
        await execute(sink);
        return new QueryExecutionSummary(QueryStatus.Completed, TimeSpan.FromMilliseconds(12));
    }

    public Task<QueryExecutionSummary> ExecuteSqlAsync(
        string queryId,
        string sql,
        QueryConnection connection,
        IResultSink sink,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task CancelAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}
