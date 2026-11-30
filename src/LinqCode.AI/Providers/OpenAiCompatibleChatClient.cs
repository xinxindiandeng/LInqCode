using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;

namespace LinqCode.AI.Providers;

/// <summary>直接对接 OpenAI 兼容的 /chat/completions，避免额外 SDK 依赖；重定向逐跳复检。</summary>
public sealed partial class OpenAiCompatibleChatClient : IChatClient
{
    private const int MaxRedirects = 3;
    private const int MaxErrorBodyChars = 4096;

    private readonly HttpClient _httpClient;
    private readonly EndpointValidator _validator;
    private readonly string _endpoint;
    private readonly string _model;
    private readonly string? _apiKey;
    private readonly int _maxRetries;
    private readonly TimeSpan _retryBaseDelay;
    private readonly ChatClientMetadata _metadata;

    public OpenAiCompatibleChatClient(
        AiModuleOptions options,
        string? apiKey,
        EndpointValidator validator,
        HttpMessageHandler? handler = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(validator);
        _endpoint = ResolveChatEndpoint(options.Endpoint);
        _model = options.Model;
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey;
        _maxRetries = Math.Max(0, options.MaxRetries);
        _retryBaseDelay = options.RetryBaseDelay < TimeSpan.Zero ? TimeSpan.Zero : options.RetryBaseDelay;
        _validator = validator;
        _httpClient = handler is null
            ? new HttpClient(CreateGuardedHandler(), disposeHandler: true)
            : new HttpClient(handler, disposeHandler: false);
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        _metadata = new ChatClientMetadata("openai-compatible", new Uri(options.Endpoint), options.Model);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null)
        {
            return null;
        }

        if (serviceType == typeof(IChatClient) || serviceType == typeof(ChatClientMetadata))
        {
            return serviceType == typeof(IChatClient) ? this : _metadata;
        }

        return null;
    }

    public void Dispose() => _httpClient.Dispose();

    private static string ResolveChatEndpoint(string endpoint)
    {
        var trimmed = endpoint.TrimEnd('/');
        return trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + "/chat/completions";
    }
}