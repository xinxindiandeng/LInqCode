using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics;
using System.IO.Pipes;
using Lp.Abstractions.Connections;
using Lp.Abstractions.Errors;
using Lp.Abstractions.Execution;
using Lp.Abstractions.Results;
using Lp.Diagnostics.ErrorReporting;
using Lp.Protocol;
using Lp.Protocol.Messages;
using Lp.Protocol.Rpc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using StreamJsonRpc;

namespace Lp.Runtime.Execution;

/// <summary>GUI ↔ 宿主进程会话。脚本崩溃只影响宿主，客户端自动重建一次。</summary>
public sealed class ProcessQuerySession : IQuerySession
{
    private readonly ExecutionOptions _options;
    private readonly ILogger<ProcessQuerySession> _logger;
    private readonly FormatOptions _formatOptions;
    private readonly SqlQueryRunner? _sqlRunner;
    private readonly IErrorReporter? _reporter;
    private readonly SinkRelay _relay = new();
    private Process? _process;
    private NamedPipeClientStream? _pipe;

    // 后台线程写、界面线程读（IsRunning / CancelAsync 发取消）：volatile 保证可见性，
    // 否则取消可能读到旧的宿主引用而漏发，查询看起来「取消没反应」。
    private volatile JsonRpc? _rpc;
    private volatile IHostRpc? _host;
    private volatile bool _isRunning;
    private volatile TaskCompletionSource? _runCompletion;

    public ProcessQuerySession(
        ExecutionOptions options,
        ILogger<ProcessQuerySession>? logger = null,
        FormatOptions? formatOptions = null,
        IQueryConnectionFactory? connectionFactory = null,
        IErrorReporter? reporter = null)
    {
        _options = options;
        _logger = logger ?? NullLogger<ProcessQuerySession>.Instance;
        _formatOptions = formatOptions ?? FormatOptions.Default;
        _reporter = reporter;
        _sqlRunner = connectionFactory is null
            ? null
            : new SqlQueryRunner(connectionFactory, _formatOptions);
        SessionId = Guid.NewGuid().ToString("N")[..8];
    }

    public string SessionId { get; }

    public bool IsRunning => _isRunning;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_rpc is not null)
        {
            return;
        }

        var hostPath = _options.HostPath ?? Path.Combine(AppContext.BaseDirectory, "Lp.Host.exe");
        if (!File.Exists(hostPath))
        {
            throw new FileNotFoundException("找不到查询宿主进程。", hostPath);
        }

        var pipeName = ProtocolConstants.PipePrefix + SessionId;
        _pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        _process = StartHostProcess(hostPath, pipeName);

        try
        {
            await _pipe.ConnectAsync(10_000, cancellationToken).ConfigureAwait(false);

            _rpc = RpcConnection.CreateRpc(_pipe, _relay);
            _host = _rpc.Attach<IHostRpc>();
            _rpc.StartListening();

            var hello = await _host.HelloAsync(
                    new HelloRequest(ProtocolConstants.CurrentVersion, "0.1.0", Array.Empty<string>()),
                    cancellationToken)
                .ConfigureAwait(false);

            if (!hello.Accepted)
            {
                throw new InvalidOperationException($"宿主拒绝握手：{hello.Reason}");
            }

            _logger.LogInformation("宿主已连接 Session={SessionId} Pid={Pid}", SessionId, _process.Id);
        }
        catch
        {
            // 超时/握手失败也要回收子进程与管道，否则重试会落在半初始化状态。
            ResetConnection();
            throw;
        }
    }

    public Task<QueryExecutionSummary> ExecuteAsync(
        string queryId,
        CompiledQuery query,
        IResultSink sink,
        CancellationToken cancellationToken,
        QueryConnection? connection = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(sink);
        return ExecuteCoreAsync(queryId, query, sink, connection, retry: 0, cancellationToken);
    }

    /// <summary>SQL 与参考程序一致走独立路径：不进入脚本宿主，避免脚本崩溃面。</summary>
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
        _isRunning = true;
        try
        {
            return await runner.ExecuteAsync(queryId, sql, connection, sink, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _isRunning = false;
        }
    }

    private async Task<QueryExecutionSummary> ExecuteCoreAsync(
        string queryId,
        CompiledQuery query,
        IResultSink sink,
        QueryConnection? connection,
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
                Array.Empty<string>(),
                connection?.DriverId,
                connection?.ConnectionString,
                connection?.AttachFile,
                _formatOptions.IsDarkTheme,
                query.RuntimeReferencePaths,
                _formatOptions.MaxDepth,
                _formatOptions.MaxElements,
                _formatOptions.MaxStringLength,
                _formatOptions.MaxRows,
                _formatOptions.MaxChunks);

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
        catch (Exception ex) when (ex is ConnectionLostException or IOException or InvalidOperationException or FileNotFoundException)
        {
            _logger.LogError(ex, "宿主执行失败 Query={QueryId}", queryId);
            await StopHostAsync().ConfigureAwait(false);

            if (retry == 0 && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogInformation("自动重建宿主并重试一次");
                return await ExecuteCoreAsync(queryId, query, sink, connection, retry: 1, cancellationToken)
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
            _relay.Sink = null;
            if (ReferenceEquals(_runCompletion, runCompletion))
            {
                _runCompletion = null;
            }

            runCompletion.TrySetResult();
        }
    }

    public async Task CancelAsync(CancellationToken cancellationToken)
    {
        if (!_isRunning || _host is null)
        {
            return;
        }

        try
        {
            await _host.CancelAsync(new CancelQueryRequest(SessionId), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ConnectionLostException or IOException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "发送取消请求失败");
        }

        // 查询已结束就不必空等硬取消窗口；等待期间仍可被调用方取消。
        var completion = _runCompletion;
        if (completion is not null)
        {
            try
            {
                await completion.Task
                    .WaitAsync(TimeSpan.FromMilliseconds(_options.HardCancelMs), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
        else
        {
            await Task.Delay(_options.HardCancelMs, cancellationToken).ConfigureAwait(false);
        }

        if (_isRunning)
        {
            _logger.LogWarning("软取消失败，强制结束宿主");
            await StopHostAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopHostAsync().ConfigureAwait(false);
    }

    private Process StartHostProcess(string hostPath, string pipeName)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = hostPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = _options.WorkingDirectory ?? AppContext.BaseDirectory,
        };
        startInfo.ArgumentList.Add("--pipe");
        startInfo.ArgumentList.Add(pipeName);
        if (!string.IsNullOrWhiteSpace(_options.CompileCacheRoot))
        {
            startInfo.ArgumentList.Add("--compile-root");
            startInfo.ArgumentList.Add(_options.CompileCacheRoot);
        }

        var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                _logger.LogDebug("host: {Line}", e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                _logger.LogWarning("host stderr: {Line}", e.Data);
            }
        };

        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"无法启动查询宿主：{hostPath}", ex);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private void ResetConnection()
    {
        _host = null;
        _rpc?.Dispose();
        _rpc = null;
        _pipe?.Dispose();
        _pipe = null;
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // 进程已退出
        }

        _process?.Dispose();
        _process = null;
    }

    private async Task StopHostAsync()
    {
        var rpc = _rpc;
        var host = _host;
        if (rpc is not null && host is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await host.ShutdownAsync("client-dispose", timeout.Token).ConfigureAwait(false);
                // WaitAsync 到点即取消等待，避免 Task.Delay 的计时器在操作结束后继续占用资源（CA2027）。
                await rpc.Completion.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ConnectionLostException or IOException or OperationCanceledException or ObjectDisposedException or TimeoutException)
            {
                // 宿主已退出
            }
        }

        ResetConnection();
        _isRunning = false;
        _relay.Sink = null;
    }

    private sealed class SinkRelay : IResultSink
    {
        // 回调线程读、UI 线程写，必须保证替换后的引用可见。
        private volatile IResultSink? _sink;

        public IResultSink? Sink
        {
            get => _sink;
            set => _sink = value;
        }

        public Task WriteAsync(ResultChunk chunk, CancellationToken cancellationToken) =>
            _sink?.WriteAsync(chunk, cancellationToken) ?? Task.CompletedTask;

        public Task WriteStatusAsync(QueryStatusInfo status, CancellationToken cancellationToken) =>
            _sink?.WriteStatusAsync(status, cancellationToken) ?? Task.CompletedTask;
    }
}
