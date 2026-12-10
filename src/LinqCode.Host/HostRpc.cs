using System.IO;
using System.Threading.Channels;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Results;
using LinqCode.Protocol;
using LinqCode.Protocol.Messages;
using LinqCode.Protocol.Rpc;
using LinqCode.Runtime.Controls;
using LinqCode.Runtime.Execution;
using Microsoft.Extensions.Logging;
using StreamJsonRpc;

namespace LinqCode.Host;

internal sealed class HostRpc : IHostRpc
{
    private static readonly string DefaultCompileCacheRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinqCode", "Cache", "compile");

    /// <summary>待发结果通道容量：给背压留缓冲，又不至于让一次卡顿就积压出可观内存。</summary>
    private const int ResultChannelCapacity = 256;

    private const int MaxBatchChunks = 64;
    private const int MaxBatchBytes = 256 * 1024;

    private readonly ILogger<HostRpc> _logger;
    private readonly IQueryConnectionFactory? _connectionFactory;
    private readonly string _compileCacheRoot;
    private readonly string? _expectedToken;
    private readonly TaskCompletionSource _shutdown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IResultSink? _callback;
    private IControlCommandHost? _commandHost;
    private CancellationTokenSource? _currentQuery;
    private volatile string? _currentQueryId;
    private int _busy;

    public HostRpc(
        ILogger<HostRpc> logger,
        IQueryConnectionFactory? connectionFactory = null,
        string? compileCacheRoot = null,
        string? expectedToken = null)
    {
        _logger = logger;
        _connectionFactory = connectionFactory;
        _expectedToken = expectedToken;
        var root = string.IsNullOrWhiteSpace(compileCacheRoot) ? DefaultCompileCacheRoot : compileCacheRoot;
        _compileCacheRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
    }

    public Task ShutdownRequested => _shutdown.Task;

    // IResultSink 属于传输无关的抽象层，不能为 RPC 分析器引入 StreamJsonRpc 依赖。
    // 命令执行者同理：它由界面实现，宿主只持有代理。
#pragma warning disable StreamJsonRpc0003
    public void Attach(JsonRpc rpc)
    {
        _callback = rpc.Attach<IResultSink>();
        _commandHost = rpc.Attach<IControlCommandHost>();
    }
#pragma warning restore StreamJsonRpc0003

    public Task<HelloResponse> HelloAsync(HelloRequest request, CancellationToken cancellationToken)
    {
        var versionAccepted = request.ProtocolVersion == ProtocolConstants.CurrentVersion;
        // 管道名可被同用户进程枚举；口令只告诉本宿主真正的父进程，抢连者拿不到 Hello 通行证。
        var tokenAccepted = _expectedToken is null
            || string.Equals(request.Token, _expectedToken, StringComparison.Ordinal);
        var accepted = versionAccepted && tokenAccepted;
        _logger.LogInformation(
            "握手请求 版本={Version} 令牌匹配={TokenAccepted} 接受={Accepted}",
            request.ProtocolVersion,
            tokenAccepted,
            accepted);
        var reason = accepted
            ? null
            : !versionAccepted
                ? $"协议版本不匹配：客户端 {request.ProtocolVersion}，宿主 {ProtocolConstants.CurrentVersion}"
                : "握手令牌不匹配";
        return Task.FromResult(new HelloResponse(
            ProtocolConstants.CurrentVersion,
            accepted,
            reason,
            "0.1.0"));
    }

    public async Task<ExecuteQueryResponse> ExecuteAsync(
        ExecuteQueryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_callback is null)
        {
            throw new InvalidOperationException("结果回调尚未附加。");
        }

        var assemblyPath = ValidateAssemblyPath(request.AssemblyPath);
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            throw new InvalidOperationException("宿主已有查询在执行。");
        }

        // 有界通道把「界面处理不过来」变成对脚本产出端的背压，而不是无限制堆积内存。
        var channel = Channel.CreateBounded<ResultChunk>(new BoundedChannelOptions(ResultChannelCapacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _currentQuery = linked;
        _currentQueryId = request.QueryId;
        var pump = Task.Run(() => PumpAsync(channel.Reader, _callback, linked), CancellationToken.None);

        try
        {
            // 反向通道：脚本里的 Focus / Eval 要落到界面的结果区上，
            // 中间只隔着这一层 RPC 代理。按 queryId 登记，查询结束就撤。
            ScriptSessions.AttachHost(request.QueryId, _commandHost);

            var query = new CompiledQuery(
                request.QueryId,
                assemblyPath,
                request.PdbPath,
                request.EntryTypeName,
                request.EntryMethodName,
                request.IsProgram,
                request.AutoDumpResult,
                Array.Empty<DiagnosticInfo>())
            {
                RuntimeReferencePaths = request.ReferencePaths ?? Array.Empty<string>(),
            };

            var connection = BuildConnection(request);
            // 展示开关在宿主进程里生效：Dump 扩展与格式化器读这份静态，逐次运行按请求刷新。
            LinqCode.Core.Results.ResultDisplayOptions.ToGrid = request.ToGrid;
            LinqCode.Core.Results.ResultDisplayOptions.GenerateHeadings = request.GenerateHeadings;
            var formatOptions = FormatOptions.Default with
            {
                IsDarkTheme = request.IsDarkTheme,
                MaxDepth = request.MaxDepth,
                MaxElements = request.MaxElements,
                MaxStringLength = request.MaxStringLength,
                MaxRows = request.MaxRows,
                MaxChunks = request.MaxChunks,
                EmitPlainText = request.NeedsPlainText,
            };
            var result = await QueryExecutor.RunAsync(
                    query,
                    request.QueryId,
                    chunk => WriteChunk(channel.Writer, chunk, linked.Token),
                    formatOptions,
                    linked.Token,
                    connection is null || _connectionFactory is null
                        ? null
                        : () => _connectionFactory.Create(connection),
                    request.Args)
                .ConfigureAwait(false);

            channel.Writer.TryComplete();
            await pump.ConfigureAwait(false);

            return new ExecuteQueryResponse(
                result.Summary.Status == QueryStatus.Completed,
                result.Summary.Status,
                (long)result.Summary.Elapsed.TotalMilliseconds,
                result.Error);
        }
        finally
        {
            ScriptSessions.AttachHost(request.QueryId, null);
            _currentQuery = null;
            _currentQueryId = null;
            channel.Writer.TryComplete();
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>只允许执行本机编译缓存里的程序集，避免命名管道被同用户进程借道加载任意 DLL。</summary>
    private string ValidateAssemblyPath(string assemblyPath)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            throw new ArgumentException("程序集路径为空。", nameof(assemblyPath));
        }

        var fullPath = Path.GetFullPath(assemblyPath);
        if (!fullPath.StartsWith(_compileCacheRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("程序集不在编译缓存目录内。");
        }

        if (!string.Equals(Path.GetExtension(fullPath), ".dll", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(fullPath))
        {
            throw new FileNotFoundException("找不到编译产物。", fullPath);
        }

        return fullPath;
    }

    public Task CancelAsync(CancelQueryRequest request, CancellationToken cancellationToken)
    {
        // 取消请求排在长脚本之后才被读到是常态：脚本已结束、下一次运行又开始了的话，
        // 这条迟到的取消不能把新查询一起取消掉。
        var current = _currentQueryId;
        if (current is not null && !string.Equals(request.QueryId, current, StringComparison.Ordinal))
        {
            _logger.LogInformation("忽略过期取消请求 Query={QueryId} 当前={Current}", request.QueryId, current);
            return Task.CompletedTask;
        }

        _logger.LogInformation("收到取消请求 Query={QueryId}", request.QueryId);
        try
        {
            _currentQuery?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 查询刚好结束
        }

        return Task.CompletedTask;
    }

    public Task<SendInputResponse> SendInputAsync(SendInputRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // 认不认领由脚本侧说了算：控件没登记（会话已结束、或脚本没 Dump 过它）就是 false。
        var handled = ScriptSessions.Dispatch(request.QueryId, request.Event);
        return Task.FromResult(new SendInputResponse(handled));
    }

    public Task<PingResponse> PingAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new PingResponse(Environment.ProcessId, DateTimeOffset.UtcNow));

    public Task ShutdownAsync(string reason, CancellationToken cancellationToken)
    {
        _logger.LogInformation("宿主收到关闭请求：{Reason}", reason);
        _shutdown.TrySetResult();
        return Task.CompletedTask;
    }

    private static QueryConnection? BuildConnection(ExecuteQueryRequest request)
    {
        if (string.IsNullOrEmpty(request.DriverId) || request.ConnectionString is null)
        {
            return null;
        }

        return new QueryConnection
        {
            Name = request.ConnectionName ?? string.Empty,
            DriverId = request.DriverId,
            ConnectionString = request.ConnectionString,
            AttachFile = request.AttachFile,
        };
    }

    /// <summary>结果产出端写通道：通道满时同步等待，把背压传回脚本线程。</summary>
    /// <remarks>
    /// 消费者是独立的 <see cref="PumpAsync"/> 任务，生产者阻塞不会自锁；
    /// 客户端断开时结果泵会取消查询令牌，这里随之解除阻塞。
    /// </remarks>
    private static void WriteChunk(
        ChannelWriter<ResultChunk> writer,
        ResultChunk chunk,
        CancellationToken cancellationToken)
    {
        if (writer.TryWrite(chunk))
        {
            return;
        }

        try
        {
            writer.WriteAsync(chunk, cancellationToken).AsTask().GetAwaiter().GetResult();
        }
        catch (ChannelClosedException)
        {
            // 查询已收尾，晚到的块直接丢弃。
        }
    }

    private async Task PumpAsync(
        ChannelReader<ResultChunk> reader,
        IResultSink callback,
        CancellationTokenSource query)
    {
        var batch = new ResultBatchBuffer(MaxBatchChunks, MaxBatchBytes);
        try
        {
            while (await reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (reader.TryRead(out var chunk))
                {
                    if (batch.Add(chunk))
                    {
                        await FlushAsync(callback, batch).ConfigureAwait(false);
                    }
                }

                // 通道暂时读空：不足一批的尾巴立刻发出去，流式结果不会卡到下一批或查询结束。
                await FlushAsync(callback, batch).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is ConnectionLostException or IOException or ObjectDisposedException)
        {
            _logger.LogWarning("结果回传中断：{Message}", ex.Message);
            // 客户端已断开：取消查询，避免产出端在写满的有界通道上永久阻塞。
            query.Cancel();
        }
    }

    private static Task FlushAsync(IResultSink callback, ResultBatchBuffer batch) =>
        batch.Count == 0
            ? Task.CompletedTask
            : callback.WriteBatchAsync(batch.Drain(), CancellationToken.None);
}
