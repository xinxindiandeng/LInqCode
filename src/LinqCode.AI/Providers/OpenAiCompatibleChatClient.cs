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
public sealed class OpenAiCompatibleChatClient : IChatClient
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

    /// <summary>
    /// 连接时复检：校验阶段解析一次 DNS，真正连接时 HttpClient 会再解析一次——
    /// 短 TTL 域名可在两次解析间切到私网地址（DNS rebinding 绕过 SSRF 校验）。
    /// <see cref="SocketsHttpHandler.ConnectCallback"/> 让连接只用「本回调刚校验过的地址」，
    /// 消灭第二次解析。
    /// </summary>
    private static SocketsHttpHandler CreateGuardedHandler()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            // 连接超时兜底：调用方 token 覆盖不到的半开连接不会永久挂起。
            ConnectTimeout = TimeSpan.FromSeconds(30),
        };
        handler.ConnectCallback = async (context, cancellationToken) =>
        {
            var host = context.DnsEndPoint.Host;
            var addresses = IPAddress.TryParse(host, out var literal)
                ? [literal]
                : await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            if (addresses.Length == 0 || addresses.Any(EndpointValidator.IsBlockedAddress))
            {
                throw new AiException(
                    AiErrorCodes.EndpointRejected,
                    "AI 端点在连接时解析到非公网地址（可能的 DNS rebinding）");
            }

            Exception? lastError = null;
            foreach (var address in addresses)
            {
                if (EndpointValidator.IsBlockedAddress(address))
                {
                    continue;
                }

                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true,
                };
                try
                {
                    await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancellationToken)
                        .ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (Exception ex) when (ex is SocketException && !cancellationToken.IsCancellationRequested)
                {
                    // 该地址连不通就试下一个（v4/v6 双栈场景）；取消则直接传播。
                    socket.Dispose();
                    lastError = ex;
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }

            throw lastError ?? new AiException(AiErrorCodes.EndpointRejected, "AI 端点没有可用地址");
        };
        return handler;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        return GetResponseCoreAsync(messages, options, cancellationToken);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var body = BuildRequest(messages, options, stream: true);
        using var response = await SendAsync(body, "text/event-stream", cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var pendingCalls = new SortedDictionary<int, ToolCallAccumulator>();
        string? finishReason = null;
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var payload = line[5..].Trim();
            if (payload.Length == 0)
            {
                continue;
            }

            if (payload == "[DONE]")
            {
                break;
            }

            using var document = ParsePayload(payload);
            ThrowIfError(document.RootElement);
            var choice = FirstChoice(document.RootElement);
            if (choice is not { } element)
            {
                continue;
            }

            if (TryGetProperty(element, "delta", out var delta))
            {
                if (TryGetProperty(delta, "content", out var content) &&
                    content.ValueKind == JsonValueKind.String &&
                    content.GetString() is { Length: > 0 } text)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, text);
                }

                if (TryGetProperty(delta, "reasoning_content", out var reasoning) &&
                    reasoning.ValueKind == JsonValueKind.String &&
                    reasoning.GetString() is { Length: > 0 } reasoningText)
                {
                    yield return new ChatResponseUpdate(
                        ChatRole.Assistant,
                        [new TextReasoningContent(reasoningText)]);
                }

                if (TryGetProperty(delta, "tool_calls", out var toolCalls) &&
                    toolCalls.ValueKind == JsonValueKind.Array)
                {
                    AccumulateToolCalls(toolCalls, pendingCalls);
                }
            }

            if (TryGetProperty(element, "finish_reason", out var finish) &&
                finish.ValueKind == JsonValueKind.String)
            {
                finishReason = finish.GetString();
            }
        }

        if (pendingCalls.Count > 0)
        {
            var contents = new List<AIContent>(pendingCalls.Count);
            foreach (var accumulator in pendingCalls.Values)
            {
                if (accumulator.Name is not null)
                {
                    contents.Add(accumulator.ToContent());
                }
            }

            if (contents.Count > 0)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, contents);
            }
        }

        yield return new ChatResponseUpdate
        {
            Role = ChatRole.Assistant,
            FinishReason = ToFinishReason(finishReason),
        };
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

    private async Task<ChatResponse> GetResponseCoreAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        CancellationToken cancellationToken)
    {
        var body = BuildRequest(messages, options, stream: false);
        using var response = await SendAsync(body, "application/json", cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        ThrowIfError(document.RootElement);

        var choice = FirstChoice(document.RootElement) ?? throw Protocol("响应缺少 choices");
        var contents = new List<AIContent>();
        string? finishReason = null;
        if (TryGetProperty(choice, "message", out var message))
        {
            if (TryGetProperty(message, "content", out var content) &&
                content.ValueKind == JsonValueKind.String &&
                content.GetString() is { Length: > 0 } text)
            {
                contents.Add(new TextContent(text));
            }

            if (TryGetProperty(message, "reasoning_content", out var reasoning) &&
                reasoning.ValueKind == JsonValueKind.String &&
                reasoning.GetString() is { Length: > 0 } reasoningText)
            {
                contents.Add(new TextReasoningContent(reasoningText));
            }

            if (TryGetProperty(message, "tool_calls", out var toolCalls) &&
                toolCalls.ValueKind == JsonValueKind.Array)
            {
                foreach (var toolCall in toolCalls.EnumerateArray())
                {
                    var call = ParseToolCall(toolCall);
                    if (call is not null)
                    {
                        contents.Add(call);
                    }
                }
            }
        }

        if (TryGetProperty(choice, "finish_reason", out var finish) &&
            finish.ValueKind == JsonValueKind.String)
        {
            finishReason = finish.GetString();
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
        {
            FinishReason = ToFinishReason(finishReason),
            ModelId = _model,
            RawRepresentation = document.RootElement.Clone(),
        };
    }

    private async Task<HttpResponseMessage> SendAsync(
        byte[] body,
        string accept,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await SendOnceAsync(body, accept, cancellationToken);
            }
            catch (AiException exception) when (
                exception.IsRetryable &&
                attempt < _maxRetries &&
                !cancellationToken.IsCancellationRequested)
            {
                var delayMs = Math.Min(
                    5_000,
                    _retryBaseDelay.TotalMilliseconds * Math.Pow(2, attempt));
                if (delayMs > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken);
                }
            }
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        byte[] body,
        string accept,
        CancellationToken cancellationToken)
    {
        var uri = await _validator.ValidateAsync(_endpoint, cancellationToken);
        for (var attempt = 0; attempt <= MaxRedirects; attempt++)
        {
            using var request = CreateRequest(uri, body, accept);
            var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (IsRedirect(response.StatusCode) && attempt < MaxRedirects)
            {
                var location = response.Headers.Location;
                if (location is null)
                {
                    response.Dispose();
                    throw Protocol("重定向响应缺少 Location");
                }

                var target = location.IsAbsoluteUri ? location : new Uri(uri, location);
                uri = await _validator.ValidateRedirectAsync(target, cancellationToken);
                response.Dispose();
                continue;
            }

            if ((int)response.StatusCode is >= 300 and < 400)
            {
                response.Dispose();
                throw Protocol("AI 端点重定向次数过多");
            }

            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            var error = await CreateStatusErrorAsync(response, cancellationToken);
            response.Dispose();
            throw error;
        }

        throw Protocol("AI 端点重定向次数过多");
    }

    private HttpRequestMessage CreateRequest(Uri uri, byte[] body, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        request.Headers.UserAgent.ParseAdd("LinqCode.AI/1.0");
        if (_apiKey is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        }

        return request;
    }

    private static async Task<AiException> CreateStatusErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = string.Empty;
        try
        {
            body = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
        }

        var message = Redactor.Redact(body, MaxErrorBodyChars);
        if (message.Length == 0)
        {
            message = response.ReasonPhrase ?? "未知错误";
        }

        var code = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AiErrorCodes.Unauthorized,
            HttpStatusCode.TooManyRequests => AiErrorCodes.RateLimited,
            HttpStatusCode.RequestTimeout or HttpStatusCode.GatewayTimeout => AiErrorCodes.Timeout,
            _ => AiErrorCodes.ProviderError,
        };
        var retryable = response.StatusCode is
            HttpStatusCode.RequestTimeout or
            HttpStatusCode.TooManyRequests or
            HttpStatusCode.InternalServerError or
            HttpStatusCode.BadGateway or
            HttpStatusCode.ServiceUnavailable or
            HttpStatusCode.GatewayTimeout;

        return new AiException(
            code,
            $"AI 服务返回 {(int)response.StatusCode}：{message}")
        {
            IsRetryable = retryable,
        };
    }

    private byte[] BuildRequest(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        bool stream)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("model", options?.ModelId ?? _model);
            writer.WriteBoolean("stream", stream);
            writer.WriteNumber("max_tokens", options?.MaxOutputTokens ?? 2048);

            if (options?.Temperature is { } temperature)
            {
                writer.WriteNumber("temperature", temperature);
            }

            writer.WriteStartArray("messages");
            foreach (var message in messages)
            {
                WriteMessage(writer, message);
            }

            writer.WriteEndArray();

            var tools = options?.Tools?
                .OfType<AIFunctionDeclaration>()
                .ToArray() ?? [];
            if (tools.Length > 0)
            {
                writer.WriteStartArray("tools");
                foreach (var tool in tools)
                {
                    writer.WriteStartObject();
                    writer.WriteString("type", "function");
                    writer.WriteStartObject("function");
                    writer.WriteString("name", tool.Name);
                    if (!string.IsNullOrWhiteSpace(tool.Description))
                    {
                        writer.WriteString("description", tool.Description);
                    }

                    writer.WritePropertyName("parameters");
                    if (tool.JsonSchema.ValueKind == JsonValueKind.Undefined)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("type", "object");
                        writer.WriteEndObject();
                    }
                    else
                    {
                        tool.JsonSchema.WriteTo(writer);
                    }

                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        return buffer.ToArray();
    }

    private static void WriteMessage(Utf8JsonWriter writer, ChatMessage message)
    {
        var calls = message.Contents.OfType<FunctionCallContent>().ToArray();
        var result = message.Contents.OfType<FunctionResultContent>().FirstOrDefault();
        writer.WriteStartObject();
        writer.WriteString("role", result is not null ? "tool" : ToWireRole(message.Role));

        var text = message.Text;
        if (!string.IsNullOrEmpty(text))
        {
            writer.WriteString("content", text);
        }
        else if (calls.Length == 0 && result is null)
        {
            writer.WriteString("content", string.Empty);
        }
        else
        {
            writer.WriteNull("content");
        }

        if (result is not null)
        {
            writer.WriteString("tool_call_id", result.CallId);
        }

        if (calls.Length > 0)
        {
            writer.WriteStartArray("tool_calls");
            foreach (var call in calls)
            {
                writer.WriteStartObject();
                writer.WriteString("id", call.CallId);
                writer.WriteString("type", "function");
                writer.WriteStartObject("function");
                writer.WriteString("name", call.Name);
                writer.WriteString("arguments", JsonSerializer.Serialize(call.Arguments));
                writer.WriteEndObject();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }

    private static string ToWireRole(ChatRole role)
    {
        if (role == ChatRole.System)
        {
            return "system";
        }

        if (role == ChatRole.Assistant)
        {
            return "assistant";
        }

        if (role == ChatRole.Tool)
        {
            return "tool";
        }

        return "user";
    }

    private static void AccumulateToolCalls(
        JsonElement toolCalls,
        SortedDictionary<int, ToolCallAccumulator> pending)
    {
        foreach (var item in toolCalls.EnumerateArray())
        {
            if (!TryGetProperty(item, "index", out var index) ||
                !index.TryGetInt32(out var position))
            {
                position = pending.Count;
            }

            if (!pending.TryGetValue(position, out var accumulator))
            {
                accumulator = new ToolCallAccumulator();
                pending[position] = accumulator;
            }

            if (TryGetProperty(item, "id", out var id) && id.ValueKind == JsonValueKind.String)
            {
                accumulator.CallId = id.GetString();
            }

            if (TryGetProperty(item, "function", out var function))
            {
                if (TryGetProperty(function, "name", out var name) &&
                    name.ValueKind == JsonValueKind.String)
                {
                    accumulator.Name = name.GetString();
                }

                if (TryGetProperty(function, "arguments", out var arguments) &&
                    arguments.ValueKind == JsonValueKind.String)
                {
                    accumulator.Arguments.Append(arguments.GetString());
                }
            }
        }
    }

    private static FunctionCallContent? ParseToolCall(JsonElement item)
    {
        if (!TryGetProperty(item, "function", out var function) ||
            !TryGetProperty(function, "name", out var name) ||
            name.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var callId = TryGetProperty(item, "id", out var id) && id.ValueKind == JsonValueKind.String
            ? id.GetString() ?? string.Empty
            : string.Empty;
        var argumentsJson = TryGetProperty(function, "arguments", out var arguments) &&
            arguments.ValueKind == JsonValueKind.String
            ? arguments.GetString()
            : null;

        return CreateCall(callId, name.GetString()!, argumentsJson);
    }

    private static FunctionCallContent CreateCall(string callId, string name, string? argumentsJson)
    {
        IDictionary<string, object?> arguments;
        try
        {
            arguments = string.IsNullOrWhiteSpace(argumentsJson)
                ? new Dictionary<string, object?>(StringComparer.Ordinal)
                : JsonSerializer.Deserialize<Dictionary<string, object?>>(argumentsJson) ??
                    new Dictionary<string, object?>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            arguments = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["raw"] = argumentsJson,
            };
        }

        return new FunctionCallContent(callId, name, arguments);
    }

    private static JsonDocument ParsePayload(string payload)
    {
        try
        {
            return JsonDocument.Parse(payload);
        }
        catch (JsonException exception)
        {
            throw new AiException(AiErrorCodes.ProtocolError, "AI 流式响应不是合法 JSON", exception);
        }
    }

    private static void ThrowIfError(JsonElement root)
    {
        if (!TryGetProperty(root, "error", out var error) || error.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        var message = TryGetProperty(error, "message", out var value) &&
            value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
        throw new AiException(
            AiErrorCodes.ProviderError,
            Redactor.Redact(message ?? "AI 服务返回错误"));
    }

    private static JsonElement? FirstChoice(JsonElement root)
    {
        if (!TryGetProperty(root, "choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array ||
            choices.GetArrayLength() == 0)
        {
            return null;
        }

        return choices[0];
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static bool IsRedirect(HttpStatusCode status) => status switch
    {
        HttpStatusCode.MovedPermanently or
        HttpStatusCode.Found or
        HttpStatusCode.SeeOther or
        HttpStatusCode.TemporaryRedirect or
        HttpStatusCode.PermanentRedirect => true,
        _ => false,
    };

    private static ChatFinishReason? ToFinishReason(string? value) => value switch
    {
        "stop" => ChatFinishReason.Stop,
        "tool_calls" => ChatFinishReason.ToolCalls,
        "length" => ChatFinishReason.Length,
        "content_filter" => ChatFinishReason.ContentFilter,
        _ => null,
    };

    private static AiException Protocol(string message) =>
        new(AiErrorCodes.ProtocolError, message);

    private sealed class ToolCallAccumulator
    {
        public string? CallId { get; set; }

        public string? Name { get; set; }

        public StringBuilder Arguments { get; } = new();

        public FunctionCallContent ToContent() =>
            CreateCall(CallId ?? string.Empty, Name!, Arguments.ToString());
    }
}