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
}
