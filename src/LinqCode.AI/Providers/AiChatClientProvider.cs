using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Providers;

public interface IAiChatClientProvider
{
    Task<IChatClient> GetAsync(CancellationToken cancellationToken);
}

/// <summary>按当前配置惰性创建客户端；配置变更后下一请求自动重建。</summary>
/// <remarks>
/// 并发与生命周期：旧客户端**不立即 Dispose**——调用方可能正用它做流式请求（SSE 挂在它的
/// HttpClient 上）。置换时旧实例进入退役队列，保留 <see cref="RetireGrace"/> 宽限期，
/// 让在途请求自然结束后再释放；期间拿过旧实例的调用方不受影响。
/// </remarks>
public sealed class AiChatClientProvider : IAiChatClientProvider, IDisposable
{
    /// <summary>退役客户端的存活宽限期。需覆盖一次流式请求的最长时长（含重试）。</summary>
    private static readonly TimeSpan RetireGrace = TimeSpan.FromMinutes(5);

    private sealed record CacheEntry(IChatClient Client, string CacheKey);

    private readonly record struct RetiredEntry(IChatClient Client, DateTimeOffset RetiredAt);

    private readonly AiModuleOptions _options;
    private readonly IAiSettingsService _settings;
    private readonly ISecretStore? _secrets;
    private readonly EndpointValidator _validator;
    private readonly HttpMessageHandler? _handler;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<RetiredEntry> _retired = [];
    private volatile CacheEntry? _entry;
    private bool _disposed;

    public AiChatClientProvider(
        AiModuleOptions options,
        IAiSettingsService settings,
        EndpointValidator validator,
        ISecretStore? secrets = null,
        HttpMessageHandler? handler = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _secrets = secrets;
        _handler = handler;
    }

    public async Task<IChatClient> GetAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var profile = _settings.Current.ActiveProfile;
        if (profile is null)
        {
            throw new AiException(AiErrorCodes.Disabled, "没有可用的 AI 配置。");
        }

        if (!profile.Enabled)
        {
            throw new AiException(AiErrorCodes.Disabled, "当前 AI 配置已禁用。");
        }

        var cacheKey = string.Join(
            '\n',
            profile.Id,
            profile.Endpoint,
            profile.Model,
            profile.KeyReference,
            profile.Temperature?.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            profile.MaxOutputTokens,
            profile.RequestTimeoutSeconds);
        // 单字段一次读取：Client 与 CacheKey 永远来自同一份置换，不会读到混合状态。
        var entry = _entry;
        if (entry is not null && string.Equals(entry.CacheKey, cacheKey, StringComparison.Ordinal))
        {
            return entry.Client;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            entry = _entry;
            if (entry is not null && string.Equals(entry.CacheKey, cacheKey, StringComparison.Ordinal))
            {
                return entry.Client;
            }

            string? key = null;
            if (_secrets is { IsAvailable: true } &&
                !string.IsNullOrWhiteSpace(profile.KeyReference))
            {
                key = await _secrets.GetAsync(profile.KeyReference, cancellationToken).ConfigureAwait(false);
            }

            var options = _options with
            {
                Endpoint = profile.Endpoint,
                Model = profile.Model,
                KeyReference = profile.KeyReference,
                Temperature = profile.Temperature,
                MaxOutputTokens = profile.MaxOutputTokens,
                RequestTimeout = TimeSpan.FromSeconds(profile.RequestTimeoutSeconds),
            };
            var client = new OpenAiCompatibleChatClient(options, key, _validator, _handler);
            Retire(_entry);
            _entry = new CacheEntry(client, cacheKey);
            SweepRetired();
            return client;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        // 退出路径不再等宽限期：连同退役队列一次性释放。
        if (_entry is { } entry)
        {
            entry.Client.Dispose();
        }

        foreach (var retired in _retired)
        {
            retired.Client.Dispose();
        }

        _retired.Clear();
        _gate.Dispose();
    }

    private void Retire(CacheEntry? previous)
    {
        if (previous is not null)
        {
            _retired.Add(new RetiredEntry(previous.Client, DateTimeOffset.UtcNow));
        }
    }

    private void SweepRetired()
    {
        var cutoff = DateTimeOffset.UtcNow - RetireGrace;
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (_retired[i].RetiredAt <= cutoff)
            {
                _retired[i].Client.Dispose();
                _retired.RemoveAt(i);
            }
        }
    }
}
