using System.Collections.Concurrent;

namespace LinqCode.Modularity;

/// <summary>同一 key 的激活合并为一次执行；不同调用方只等待共享结果。</summary>
public sealed class ActivationScheduler
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _inFlight =
        new(StringComparer.Ordinal);

    public async Task RunAsync(
        string key,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(operation);

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var existing = _inFlight.GetOrAdd(key, completion);
        if (!ReferenceEquals(existing, completion))
        {
            // 只等共享结果：自己的 token 取消时仅自己收到 TaskCanceledException，
            // 不影响其他等待者（共享任务的成败由执行方决定）。
            await existing.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        // 合并执行不用首调用方的 token 驱动：否则首个调用方取消会把共享 completion
        // 置为 Canceled，其他 token 未取消的等待者也被无端判失败。
        // 激活是幂等且必须完成的工作，取消语义只作用于「等待」本身。
        _ = ExecuteAsync(key, completion, operation, CancellationToken.None);
        await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ExecuteAsync(
        string key,
        TaskCompletionSource completion,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await operation(cancellationToken).ConfigureAwait(false);
            completion.TrySetResult();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            completion.TrySetCanceled(cancellationToken);
        }
        catch (Exception exception)
        {
            completion.TrySetException(exception);
        }
        finally
        {
            if (_inFlight.TryGetValue(key, out var current) && ReferenceEquals(current, completion))
            {
                _inFlight.TryRemove(key, out _);
            }
        }
    }
}
