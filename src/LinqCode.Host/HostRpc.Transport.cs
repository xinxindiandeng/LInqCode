using System.IO;
using System.Threading.Channels;
using LinqCode.Abstractions.Results;
using LinqCode.Protocol;
using Microsoft.Extensions.Logging;
using StreamJsonRpc;

namespace LinqCode.Host;

// 结果回传侧：有界通道、背压写入与分批泵送（与 RPC 方法表分开）。
internal sealed partial class HostRpc
{
    /// <summary>待发结果通道容量：给背压留缓冲，又不至于让一次卡顿就积压出可观内存。</summary>
    private const int ResultChannelCapacity = 256;

    private const int MaxBatchChunks = 64;
    private const int MaxBatchBytes = 256 * 1024;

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
