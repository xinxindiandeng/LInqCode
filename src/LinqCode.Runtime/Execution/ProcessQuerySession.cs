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

/// <summary>GUI ↔ 宿主进程会话。脚本崩溃只影响宿主，客户端自动重建一次。</summary>
public sealed partial class ProcessQuerySession : IQuerySession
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

    /// <summary>当前运行的查询标识：软取消要带上它，避免迟到的取消误伤下一次运行。</summary>
    private volatile string? _runningQueryId;
    private volatile TaskCompletionSource? _runCompletion;
    private volatile CancellationTokenSource? _sqlCancellation;

    // StartAsync 的检查-置位必须串行化：并发调用（双击运行、UI 防抖失效）会各自启动
    // 一套宿主进程/管道，先启动的引用被覆盖成无人回收的孤儿进程。
    private readonly SemaphoreSlim _startGate = new(1, 1);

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

    public bool IsRunning => _isRunning || _sqlCancellation is not null;

    public async ValueTask DisposeAsync()
    {
        await StopHostAsync().ConfigureAwait(false);
        _startGate.Dispose();
    }
}
