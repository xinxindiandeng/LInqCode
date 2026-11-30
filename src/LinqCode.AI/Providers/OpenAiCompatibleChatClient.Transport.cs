using System.Net;
using System.Net.Http.Headers;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;

namespace LinqCode.AI.Providers;

// HTTP 传输层：重试退避、逐跳重定向复检、状态码映射到 AiErrorCodes。
public sealed partial class OpenAiCompatibleChatClient
{

    private async Task<HttpResponseMessage> SendAsync(
        byte[] body,
        string accept,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await SendOnceAsync(body, accept, cancellationToken).ConfigureAwait(false);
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
                    await Task.Delay(TimeSpan.FromMilliseconds(delayMs), cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(
        byte[] body,
        string accept,
        CancellationToken cancellationToken)
    {
        var uri = await _validator.ValidateAsync(_endpoint, cancellationToken).ConfigureAwait(false);
        for (var attempt = 0; attempt <= MaxRedirects; attempt++)
        {
            using var request = CreateRequest(uri, body, accept);
            var response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (IsRedirect(response.StatusCode) && attempt < MaxRedirects)
            {
                var location = response.Headers.Location;
                if (location is null)
                {
                    response.Dispose();
                    throw Protocol("重定向响应缺少 Location");
                }

                var target = location.IsAbsoluteUri ? location : new Uri(uri, location);
                uri = await _validator.ValidateRedirectAsync(target, cancellationToken).ConfigureAwait(false);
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

            var error = await CreateStatusErrorAsync(response, cancellationToken).ConfigureAwait(false);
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
            body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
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

    private static bool IsRedirect(HttpStatusCode status) => status switch
    {
        HttpStatusCode.MovedPermanently or
        HttpStatusCode.Found or
        HttpStatusCode.SeeOther or
        HttpStatusCode.TemporaryRedirect or
        HttpStatusCode.PermanentRedirect => true,
        _ => false,
    };
}