using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.IO.Pipes;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Errors;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Protocol;
using LinqCode.Protocol.Messages;
using LinqCode.Protocol.Rpc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamJsonRpc;

namespace LinqCode.Runtime.Execution;

public sealed partial class ProcessQuerySession : IQuerySession
{
    // 执行：查询入口、SQL 入口、以及两者共用的核心流水线（含结果转发与异常归一）。
    public Task<QueryExecutionSummary> ExecuteAsync(
        string queryId,
        CompiledQuery query,
        IResultSink sink,
        CancellationToken cancellationToken,
        QueryConnection? connection = null,
        IReadOnlyList<string>? arguments = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(sink);
        return ExecuteCoreAsync(queryId, query, sink, connection, arguments, retry: 0, cancellationToken);
    }

    /// <summary>SQL 与参考程序一致走独立路径：不进入脚本宿主，避免脚本崩溃面。</summary>
    /// <remarks>
    /// SQL 运行不置 <see cref="_isRunning"/>（那是宿主内执行的标志）：否则 CancelAsync
    /// 在硬取消窗口后看到「仍在运行」会把完全健康的宿主进程杀掉。SQL 取消走独立的
    /// <see cref="_sqlCancellation"/>，直接取消 runner，不碰宿主。
    /// </remarks>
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
        var sqlCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _sqlCancellation = sqlCancellation;
        try
        {
            return await runner.ExecuteAsync(queryId, sql, connection, sink, sqlCancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            if (ReferenceEquals(_sqlCancellation, sqlCancellation))
            {
                _sqlCancellation = null;
            }

            sqlCancellation.Dispose();
        }
    }

    private async Task<QueryExecutionSummary> ExecuteCoreAsync(
        string queryId,
        CompiledQuery query,
        IResultSink sink,
        QueryConnection? connection,
        IReadOnlyList<string>? arguments,
        int retry,
        CancellationToken cancellationToken)
    {
        var runCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _runCompletion = runCompletion;
        try
        {
            if (_rpc is null || _process is null || _process.HasExited)
            {
                if (_process is not null)
                {
                    _logger.LogWarning("宿主已退出，重建");
                    ResetConnection();
                }

                await StartAsync(cancellationToken).ConfigureAwait(false);
            }

            _relay.Sink = sink;
            _isRunning = true;
            _runningQueryId = queryId;

            await sink.WriteStatusAsync(new QueryStatusInfo(queryId, QueryStatus.Running, null, 0), cancellationToken)
                .ConfigureAwait(false);

            var request = new ExecuteQueryRequest(
                queryId,
                query.AssemblyPath,
                query.PdbPath,
                query.EntryTypeName,
                query.EntryMethodName,
                query.IsProgram,
                query.AutoDumpResult,
                connection?.Name,
                arguments ?? Array.Empty<string>(),
                connection?.DriverId,
                connection?.ConnectionString,
                connection?.AttachFile,
                _formatOptions.IsDarkTheme,
                query.RuntimeReferencePaths,
                _formatOptions.MaxDepth,
                _formatOptions.MaxElements,
                _formatOptions.MaxStringLength,
                _formatOptions.MaxRows,
                _formatOptions.MaxChunks,
                // 展示开关是会话级的运行期状态，放在每次运行新建的请求里带过去；
                // 会话被缓存，_formatOptions 拿不到菜单里最新的勾选值。
                ResultDisplayOptions.ToGrid,
                ResultDisplayOptions.GenerateHeadings,
                // 图形界面只按 Html 渲染对象 Dump；纯文本留空可省掉宿主侧第二遍格式化。
                NeedsPlainText: false);

            var response = await _host!.ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
            var summary = new QueryExecutionSummary(
                response.Status,
                TimeSpan.FromMilliseconds(response.ElapsedMs),
                response.Error is null
                    ? null
                    : new ErrorDescriptor(response.Error.Code, response.Error.MessageKey, new object[] { response.Error.Message }));

            await sink.WriteStatusAsync(
                    new QueryStatusInfo(queryId, summary.Status, response.Error?.Message, response.ElapsedMs),
                    CancellationToken.None)
                .ConfigureAwait(false);

            return summary;
        }
        catch (OperationCanceledException)
        {
            return new QueryExecutionSummary(QueryStatus.Cancelled, TimeSpan.Zero);
        }
        catch (Exception ex) when (IsHostFailure(ex))
        {
            _logger.LogError(ex, "宿主执行失败 Query={QueryId}", queryId);
            await StopHostAsync().ConfigureAwait(false);

            // 硬取消（软取消打不断后杀掉宿主）走到的就是这里：对用户来说是「已取消」，
            // 不该再弹一条宿主故障报告，更不能自动重跑脚本。
            if (cancellationToken.IsCancellationRequested)
            {
                return new QueryExecutionSummary(QueryStatus.Cancelled, TimeSpan.Zero);
            }

            if (retry == 0 && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation("自动重建宿主并重试一次");
                return await ExecuteCoreAsync(queryId, query, sink, connection, arguments, retry: 1, cancellationToken)
                    .ConfigureAwait(false);
            }

            var reportId = _reporter?.Report(ex, new ErrorContext
            {
                Source = ErrorSource.Host,
                ComponentId = "ProcessQuerySession",
                Operation = queryId,
                CorrelationId = queryId,
                Attributes = new Dictionary<string, string> { ["session"] = SessionId },
            });
            var payload = new ErrorPayload(
                "HOST.PROCESS_EXITED",
                "Error.HostFailed",
                ex.Message,
                null,
                ex.GetType().FullName,
                ReportId: string.IsNullOrEmpty(reportId) || reportId == "--------" ? null : reportId);
            try
            {
                await sink.WriteAsync(
                        new ResultChunk(queryId, 0, ResultPayloadKind.Error, null, payload.Message, null, payload, DateTimeOffset.Now),
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception writeEx) when (writeEx is IOException or ConnectionLostException)
            {
                // 客户端链路已断开，无法再写结果
            }

            return new QueryExecutionSummary(
                QueryStatus.Failed,
                TimeSpan.Zero,
                new ErrorDescriptor("HOST.PROCESS_EXITED", "Error.HostFailed", new object[] { ex.Message }));
        }
        finally
        {
            _isRunning = false;
            _runningQueryId = null;
            _relay.Sink = null;
            if (ReferenceEquals(_runCompletion, runCompletion))
            {
                _runCompletion = null;
            }

            runCompletion.TrySetResult();
        }
    }
}
