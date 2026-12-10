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

        var host = _host;
        if (!_isRunning || host is null)
        {
            return;
        }

        // 软取消只能尽力而为，不能等回包：宿主的请求是串行处理的，长脚本跑着时这一帧
        // 取消请求排到脚本结束才被读到（实测 Thread.Sleep(60000) 期间回包迟到整整 60 秒），
        // 在这里 await 会把后面的硬取消窗口一起拖没。真正生效的软取消是调用方对
        // ExecuteAsync 令牌的 Cancel——StreamJsonRpc 的 $/cancelRequest 通知走的是侧信道。
        _ = SendSoftCancelAsync(host);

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

    /// <summary>尽力发出软取消请求；回包可能迟到到脚本结束之后，异常只记日志。</summary>
    private async Task SendSoftCancelAsync(IHostRpc host)
    {
        try
        {
            await host.CancelAsync(
                    new CancelQueryRequest(_runningQueryId ?? SessionId),
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // 硬取消杀掉宿主时这条迟到的请求随连接一起消失，属预期；它是即发即忘的任务，不能带异常出去。
            _logger.LogDebug(ex, "发送取消请求失败");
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
