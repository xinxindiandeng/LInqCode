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
    // 取消：先断 SQL 的令牌，再向宿主发取消；IsHostFailure 决定「宿主已死」还是「只是一次失败」。
    public async Task CancelAsync(CancellationToken cancellationToken)
    {
        // SQL 路径：直接取消 runner 自己的链路 CTS。不进入下面的宿主取消流程——
        // SQL 执行根本不在宿主里，杀宿主只会毁掉健康的 RPC 连接。
        var sqlCancellation = _sqlCancellation;
        if (sqlCancellation is not null)
        {
            try
            {
                sqlCancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // SQL 运行恰好在读取与取消之间收尾：无需取消。
            }

            return;
        }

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

    /// <summary>
    /// 归因判断：只有「宿主侧」失败才允许杀宿主重建。
    /// <see cref="InvalidOperationException"/> 不能一概而论——sink/流式管道的本地逻辑错误
    /// 也会抛它，以前会被误归因为宿主故障，杀掉健康宿主并把副作用脚本重跑一次。
    /// 因此只在宿主进程确实已退出（或从未连上）时才归因宿主。
    /// </summary>
    private bool IsHostFailure(Exception ex) =>
        ex is ConnectionLostException or IOException or FileNotFoundException
        || (ex is InvalidOperationException && (_process is null || _process.HasExited));
}
