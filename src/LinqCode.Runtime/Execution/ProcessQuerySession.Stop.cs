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
    // 停止：等运行结束、关 RPC、杀进程、回收管道。
    private async Task StopHostAsync()
    {
        var rpc = _rpc;
        var host = _host;
        if (rpc is not null && host is not null)
        {
            // 优雅关闭只给一小段窗口，而且不能直接 await 回包：宿主是串行处理请求的，
            // 长脚本跑着时这条关闭请求会排到脚本结束才被读到，超时标记形同虚设
            // （实测 Thread.Sleep(60000) 让「2 秒超时」实际等了 60 秒）。
            await Task.WhenAny(ShutdownQuietlyAsync(host), Task.Delay(TimeSpan.FromSeconds(2)))
                .ConfigureAwait(false);
        }

        ResetConnection();
        _isRunning = false;
        _relay.Sink = null;
    }

    /// <summary>请求宿主退出；连接先一步断开是预期，异常只记日志不让它冒泡。</summary>
    private async Task ShutdownQuietlyAsync(IHostRpc host)
    {
        try
        {
            await host.ShutdownAsync("client-dispose", CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "关闭宿主请求未完成");
        }
    }
}
