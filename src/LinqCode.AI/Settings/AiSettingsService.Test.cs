using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;
using LinqCode.AI.Safety;

namespace LinqCode.AI.Settings;

public sealed partial class AiSettingsService : IAiSettingsService, IDisposable
{
    // 连通性测试：请求模型的 /models 端点，端点拼装与请求必须同片。
    public async Task<AiConnectionTestResult> TestAsync(
        string profileId,
        CancellationToken cancellationToken)
    {
        var profile = FindProfile(profileId);
        if (profile is null)
        {
            return new AiConnectionTestResult(false, "未知的 AI 配置。");
        }

        string? key = null;
        if (_secrets is { IsAvailable: true } && !string.IsNullOrWhiteSpace(profile.KeyReference))
        {
            key = await _secrets.GetAsync(profile.KeyReference, cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            return new AiConnectionTestResult(false, "当前配置没有可用的 API Key。");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var client = _handler is null
            ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }, disposeHandler: true)
            : new HttpClient(_handler, disposeHandler: false);

        try
        {
            var uri = await _validator.ValidateAsync(ResolveModelsEndpoint(profile.Endpoint), timeout.Token).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Headers.UserAgent.ParseAdd("LinqCode.AI/1.0");
            using var response = await client.SendAsync(request, timeout.Token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return new AiConnectionTestResult(true, "连接成功。");
            }

            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            var message = Redactor.Redact(body, 512);
            return (int)response.StatusCode switch
            {
                401 or 403 => new AiConnectionTestResult(false, "认证失败，请检查 API Key。"),
                404 => new AiConnectionTestResult(
                    false,
                    "端点不提供 /models 接口；这不影响聊天，请直接发起一次对话验证。"),
                _ => new AiConnectionTestResult(
                    false,
                    $"服务返回 {(int)response.StatusCode}：{message}"),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AiConnectionTestResult(false, "连接超时。");
        }
        catch (AiException exception)
        {
            return new AiConnectionTestResult(false, Redactor.Redact(exception.Message));
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            return new AiConnectionTestResult(false, Redactor.Redact(exception.Message));
        }
    }

    private static string ResolveModelsEndpoint(string endpoint)
    {
        var trimmed = endpoint.TrimEnd('/');
        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/chat/completions".Length];
        }

        return trimmed.EndsWith("/models", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + "/models";
    }
}