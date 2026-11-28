using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.Arc.Verification;

/// <summary>
/// 验收进程的容器释放：AI/MCP 只实现 IAsyncDisposable，同步 Dispose 会抛异常。
/// 放到线程池上释放，避免在 Avalonia 的同步上下文里等自己。
/// </summary>
internal sealed class AsyncDisposeScope : IDisposable
{
    private ServiceProvider? _provider;

    public AsyncDisposeScope(ServiceProvider provider)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
    }

    public void Dispose()
    {
        var provider = Interlocked.Exchange(ref _provider, null);
        if (provider is null)
        {
            return;
        }

        Task.Run(async () => await provider.DisposeAsync().ConfigureAwait(false))
            .ConfigureAwait(false)
            .GetAwaiter()
            .GetResult();
    }
}
