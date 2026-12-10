using System.Data.Common;
using System.Threading.Channels;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;

namespace LinqCode.Runtime.Execution;

/// <summary>进程内执行（UseProcessIsolation=false）。脚本崩溃会拖垮宿主，仅用于调试 CLI。</summary>
public sealed class LocalQuerySession : IQuerySession
{
    private readonly FormatOptions _formatOptions;
    private readonly SqlQueryRunner? _sqlRunner;
    private readonly IQueryConnectionFactory? _connectionFactory;

    /// <summary>反向通道的执行者（结果区）；界面线程写、脚本线程读。</summary>
    private volatile IControlCommandHost? _commandHost;

    public LocalQuerySession(
        ExecutionOptions options,
        FormatOptions? formatOptions = null,
        IQueryConnectionFactory? connectionFactory = null)
    {
        _formatOptions = formatOptions ?? FormatOptions.Default;
        _connectionFactory = connectionFactory;
        _sqlRunner = connectionFactory is null ? null : new SqlQueryRunner(connectionFactory, _formatOptions);
        SessionId = Guid.NewGuid().ToString("N")[..8];
    }

    /// <summary>执行中标志：后台线程写、界面线程读，必须保证可见性。</summary>
    private volatile bool _isRunning;

    public string SessionId { get; }

    public bool IsRunning
    {
        get => _isRunning;
        private set => _isRunning = value;
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<bool> SendInputAsync(string queryId, ControlEvent controlEvent, CancellationToken cancellationToken) =>
        Task.FromResult(Controls.ScriptSessions.Dispatch(queryId, controlEvent));

    /// <inheritdoc />
    /// <remarks>
    /// 进程内没有 RPC 要绕：执行者直接就是界面那一侧的对象，脚本发命令时由
    /// <see cref="Controls.ScriptSessions"/> 按查询标识查出来直接调用。
    /// </remarks>
    public void AttachCommandHost(IControlCommandHost? host) => _commandHost = host;

    public async Task<QueryExecutionSummary> ExecuteAsync(
        string queryId,
        CompiledQuery query,
        IResultSink sink,
        CancellationToken cancellationToken,
        QueryConnection? connection = null,
        IReadOnlyList<string>? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(sink);
        IsRunning = true;
        var channel = Channel.CreateUnbounded<ResultChunk>(new UnboundedChannelOptions { SingleReader = true });
        var pump = PumpAsync(channel.Reader, sink);

        await sink.WriteStatusAsync(new QueryStatusInfo(queryId, QueryStatus.Running, null, 0), cancellationToken)
            .ConfigureAwait(false);

        QueryRunResult result;
        try
        {
            // 反向通道的执行者在查询期间有效：脚本里的 Focus / Eval 都靠这张表找到结果区。
            // 注销放在 finally：查询结束（含取消、含保活结束）后页面上的入口就该失效。
            Controls.ScriptSessions.AttachHost(queryId, _commandHost);
            result = await QueryExecutor.RunAsync(
                    query,
                    queryId,
                    chunk => channel.Writer.TryWrite(chunk),
                    _formatOptions,
                    cancellationToken,
                    CreateConnectionFactory(connection),
                    arguments)
                .ConfigureAwait(false);
        }
        finally
        {
            Controls.ScriptSessions.AttachHost(queryId, null);
            channel.Writer.TryComplete();
            await pump.ConfigureAwait(false);
            IsRunning = false;
        }

        await sink.WriteStatusAsync(
                new QueryStatusInfo(queryId, result.Summary.Status, result.Error?.Message, (long)result.Summary.Elapsed.TotalMilliseconds),
                CancellationToken.None)
            .ConfigureAwait(false);

        return result.Summary;
    }

    public async Task<QueryExecutionSummary> ExecuteSqlAsync(
        string queryId,
        string sql,
        QueryConnection connection,
        IResultSink sink,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var runner = _sqlRunner
            ?? throw new InvalidOperationException("当前会话未配置数据库连接工厂。");
        IsRunning = true;
        try
        {
            return await runner.ExecuteAsync(queryId, sql, connection, sink, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            IsRunning = false;
        }
    }

    public Task CancelAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        IsRunning = false;
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private Func<DbConnection>? CreateConnectionFactory(QueryConnection? connection)
    {
        if (connection is null)
        {
            return null;
        }

        var factory = _connectionFactory
            ?? throw new InvalidOperationException("当前会话未配置数据库连接工厂。");
        return () => factory.Create(connection);
    }

    private static async Task PumpAsync(ChannelReader<ResultChunk> reader, IResultSink sink)
    {
        await foreach (var chunk in reader.ReadAllAsync().ConfigureAwait(false))
        {
            await sink.WriteAsync(chunk, CancellationToken.None).ConfigureAwait(false);
        }
    }
}
