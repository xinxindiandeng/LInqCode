using System.Collections.Concurrent;

namespace Lp.Modularity;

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
            await existing.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        _ = ExecuteAsync(key, completion, operation, cancellationToken);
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
