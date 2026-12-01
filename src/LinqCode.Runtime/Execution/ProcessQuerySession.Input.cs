using System.IO;
using System.IO.Pipes;
using LinqCode.Abstractions.Results;
using LinqCode.Protocol.Messages;
using Microsoft.Extensions.Logging;
using StreamJsonRpc;

namespace LinqCode.Runtime.Execution;

public sealed partial class ProcessQuerySession
{
    /// <inheritdoc />
    /// <remarks>
    /// 【失败一律返回 false 而不是抛】这条路的调用方是结果区的消息回调，
    /// 用户每点一下都会走到这里；宿主已经退出、管道断了都属于「这段时间不能再点」，
    /// 抛出去只会在 WebView 的消息回调里堆一堆没人看的异常。
    /// </remarks>
    public async Task<bool> SendInputAsync(
        string queryId,
        ControlEvent controlEvent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);

        if (_host is null)
        {
            return false;
        }

        try
        {
            var response = await _host
                .SendInputAsync(new SendInputRequest(queryId, controlEvent), cancellationToken)
                .ConfigureAwait(false);
            return response.Handled;
        }
        catch (Exception ex) when (ex is ConnectionLostException or IOException or ObjectDisposedException)
        {
            _logger.LogDebug(ex, "控件事件回传失败");
            return false;
        }
    }
}
