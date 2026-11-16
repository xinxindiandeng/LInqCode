using Lp.Abstractions.Ai;
using Lp.Abstractions.Connections;
using Lp.AI.Safety;
using Microsoft.Extensions.AI;

namespace Lp.AI.Providers;

public interface IAiChatClientProvider
{
    Task<IChatClient> GetAsync(CancellationToken cancellationToken);
}

/// <summary>按当前配置惰性创建客户端；配置变更后下一请求自动重建。</summary>
public sealed class AiChatClientProvider : IAiChatClientProvider, IDisposable
{
    private readonly AiModuleOptions _options;
    private readonly IAiSettingsService _settings;
    private readonly ISecretStore? _secrets;
    private readonly EndpointValidator _validator;
    private readonly HttpMessageHandler? _handler;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IChatClient? _client;
    private string? _cacheKey;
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
        if (_client is not null && string.Equals(_cacheKey, cacheKey, StringComparison.Ordinal))
        {
            return _client;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_client is not null && string.Equals(_cacheKey, cacheKey, StringComparison.Ordinal))
            {
                return _client;
            }

            string? key = null;
            if (_secrets is { IsAvailable: true } &&
                !string.IsNullOrWhiteSpace(profile.KeyReference))
            {
                key = await _secrets.GetAsync(profile.KeyReference, cancellationToken);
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
            var previous = _client;
            _client = client;
            _cacheKey = cacheKey;
            previous?.Dispose();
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
        _client?.Dispose();
        _gate.Dispose();
    }
}