using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Results;

namespace LinqCode.Abstractions.Execution;

/// <summary>一次执行会话。GUI 与宿主进程之间的边界。</summary>
public interface IQuerySession : IAsyncDisposable
{
    string SessionId { get; }

    bool IsRunning { get; }

    Task StartAsync(CancellationToken cancellationToken);

    /// <summary>执行编译产物；结果通过 sink 流式写回。</summary>
    Task<QueryExecutionSummary> ExecuteAsync(
        string queryId,
        CompiledQuery query,
        IResultSink sink,
        CancellationToken cancellationToken,
        QueryConnection? connection = null);

    /// <summary>执行纯 SQL 查询。SQL 不经 Roslyn，结果按结果集写入网格块。</summary>
    Task<QueryExecutionSummary> ExecuteSqlAsync(
        string queryId,
        string sql,
        QueryConnection connection,
        IResultSink sink,
        CancellationToken cancellationToken);

    /// <summary>先软取消；超时后由 CancelController 强杀宿主。</summary>
    Task CancelAsync(CancellationToken cancellationToken);
}
