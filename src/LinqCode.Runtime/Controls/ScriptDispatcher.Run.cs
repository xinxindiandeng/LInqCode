using System.Diagnostics;

namespace LinqCode.Runtime.Controls;

// 执行侧：保活循环、同步泵、队列落地与释放。
public sealed partial class ScriptDispatcher
{
    /// <summary>
    /// 保活循环：按排队顺序执行事件，直到 <see cref="RequestStop"/> 或外部取消。
    /// </summary>
    /// <remarks>
    /// 【为什么不 sleep 轮询】用 <see cref="SemaphoreSlim"/> 计数唤醒：
    /// 没有事件时这条 <c>await</c> 不占线程，脚本挂起一整天也不烧 CPU。
    /// </remarks>
    /// <param name="cancellationToken">外部取消（用户按停止）。</param>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, cancellationToken);
        while (!linked.IsCancellationRequested)
        {
            try
            {
                await _signal.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            while (_queue.TryDequeue(out var work))
            {
                Execute(work);
            }
        }
    }

    /// <summary>
    /// 阻塞等一条工作并执行；超时返回 <see langword="false"/>。
    /// </summary>
    /// <remarks>
    /// 给「脚本线程自己等」的场景用（<see cref="Util.ReadLine"/> 收线）：
    /// 那时保活循环还没启动，脚本线程必须自己把事件泵出来，否则两边互等。
    /// 超时的意义是让调用方能定期看一眼取消标记 —— 用户按停止后不该再等满一整轮。
    /// </remarks>
    /// <param name="timeout">最长等待时间。</param>
    public bool WaitAndRun(TimeSpan timeout)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        try
        {
            if (!_signal.Wait(timeout))
            {
                return false;
            }
        }
        catch (ObjectDisposedException)
        {
            return false;
        }

        while (_queue.TryDequeue(out var work))
        {
            Execute(work);
        }

        return true;
    }

    /// <summary>是否已被要求停止（用户按了停止，或会话已释放）。</summary>
    public bool IsStopRequested => Volatile.Read(ref _disposed) != 0 || _stop.IsCancellationRequested;

    /// <summary>同步跑一遍排队的工作（测试与「脚本自己泵一下」用）；返回执行条数。</summary>
    public int Drain()
    {
        var count = 0;
        while (_queue.TryDequeue(out var work))
        {
            Execute(work);
            count++;
        }

        return count;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已经取消过。
        }

        Wake();
        _stop.Dispose();
        _signal.Dispose();
    }

    /// <summary>唤醒等待循环；已释放时静默（没有等待者了）。</summary>
    private void Wake()
    {
        try
        {
            _signal.Release();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or SemaphoreFullException)
        {
            // 释放后或计数溢出：都不是调用方需要处理的情况。
        }
    }

    private sealed class Scope(ScriptDispatcher? previous) : IDisposable
    {
        public void Dispose() => Current = previous;
    }

    private void Execute(Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            // 处理器抛异常不该让整个会话静默停摆：上报之后继续处理下一个事件，
            // 与 WinForms 消息泵「一个 handler 崩了，窗口还活着」的语义一致。
            if (_onError is null)
            {
                Debug.WriteLine($"控件事件处理器抛出异常：{ex}");
            }
            else
            {
                _onError(ex);
            }
        }
    }
}
