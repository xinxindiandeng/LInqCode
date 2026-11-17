using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Lp.Abstractions.Ai;
using Lp.Abstractions.Connections;
using Lp.AI.Safety;

namespace Lp.AI.Settings;

/// <summary>
/// 多配置 AI 设置；JSON 只保存端点和密钥引用，密钥正文始终落在 ISecretStore。
/// </summary>
public sealed class AiSettingsService : IAiSettingsService, IDisposable
{
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly AiModuleOptions _options;
    private readonly ISecretStore? _secrets;
    private readonly EndpointValidator _validator;
    private readonly HttpMessageHandler? _handler;
    private readonly string _path;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private AiSettingsSnapshot _current;

    public AiSettingsService(
        AiModuleOptions options,
        EndpointValidator validator,
        ISecretStore? secrets = null,
        HttpMessageHandler? handler = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _secrets = secrets;
        _handler = handler;
        Directory.CreateDirectory(options.DataRoot);
        _path = Path.Combine(options.DataRoot, "settings.json");
        _current = Load();
    }

    public AiSettingsSnapshot Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    public event EventHandler? Changed;

    public async Task SaveAsync(AiSettingsSnapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var normalized = Normalize(snapshot);
        // 写盘串行化：并发保存会同时写同一个临时文件，产生 IOException 或损坏的目标文件。
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            await WriteFileAsync(normalized, cancellationToken);
        }
        finally
        {
            _writeGate.Release();
        }

        lock (_gate)
        {
            _current = normalized;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetApiKeyAsync(
        string profileId,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var profile = FindProfile(profileId) ??
            throw new ArgumentException($"未知的 AI 配置：{profileId}", nameof(profileId));
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ArgumentException("API Key 不能为空", nameof(apiKey));
        }

        if (_secrets is not { IsAvailable: true })
        {
            throw new SecretStoreUnavailableException();
        }

        await _secrets.SetAsync(profile.KeyReference, apiKey.Trim(), cancellationToken);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task<bool> HasApiKeyAsync(string profileId, CancellationToken cancellationToken)
    {
        var profile = FindProfile(profileId);
        if (profile is null || _secrets is not { IsAvailable: true })
        {
            return false;
        }

        var value = await _secrets.GetAsync(profile.KeyReference, cancellationToken);
        return !string.IsNullOrWhiteSpace(value);
    }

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
            key = await _secrets.GetAsync(profile.KeyReference, cancellationToken);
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
            var uri = await _validator.ValidateAsync(ResolveModelsEndpoint(profile.Endpoint), timeout.Token);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Headers.UserAgent.ParseAdd("Lp.AI/1.0");
            using var response = await client.SendAsync(request, timeout.Token);
            if (response.IsSuccessStatusCode)
            {
                return new AiConnectionTestResult(true, "连接成功。");
            }

            var body = await response.Content.ReadAsStringAsync(timeout.Token);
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

    private AiProfile? FindProfile(string profileId) =>
        Current.Profiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, profileId, StringComparison.OrdinalIgnoreCase));

    private AiSettingsSnapshot Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = File.ReadAllText(_path);
                var file = JsonSerializer.Deserialize<SettingsFile>(json, JsonOptions);
                if (file is { Profiles.Count: > 0 })
                {
                    return Normalize(new AiSettingsSnapshot(file.ActiveProfileId, file.Profiles));
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // 损坏时回退默认配置；下次保存会覆盖坏文件。
        }

        var defaultProfile = new AiProfile(
            "default",
            "默认",
            _options.Endpoint,
            _options.Model,
            _options.KeyReference,
            _options.Temperature,
            _options.MaxOutputTokens,
            (int)_options.RequestTimeout.TotalSeconds);
        return new AiSettingsSnapshot(defaultProfile.Id, [defaultProfile]);
    }

    private AiSettingsSnapshot Normalize(AiSettingsSnapshot snapshot)
    {
        if (snapshot.Profiles.Count == 0)
        {
            throw new InvalidOperationException("至少需要一套 AI 配置。");
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var profiles = new List<AiProfile>(snapshot.Profiles.Count);
        foreach (var profile in snapshot.Profiles)
        {
            var id = NormalizeId(profile.Id);
            if (!ids.Add(id))
            {
                throw new InvalidOperationException($"AI 配置 id 重复：{id}");
            }

            var endpoint = profile.Endpoint.Trim().TrimEnd('/');
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                throw new InvalidOperationException($"AI 端点不是合法的 http(s) 地址：{profile.Endpoint}");
            }

            if (string.IsNullOrWhiteSpace(profile.Model))
            {
                throw new InvalidOperationException("模型名称不能为空。");
            }

            if (string.IsNullOrWhiteSpace(profile.KeyReference))
            {
                throw new InvalidOperationException("密钥引用不能为空。");
            }

            profiles.Add(profile with
            {
                Id = id,
                Name = string.IsNullOrWhiteSpace(profile.Name) ? id : profile.Name.Trim(),
                Endpoint = endpoint,
                Model = profile.Model.Trim(),
                KeyReference = profile.KeyReference.Trim(),
                Temperature = profile.Temperature is { } temperature
                    ? Math.Clamp(temperature, 0f, 2f)
                    : null,
                MaxOutputTokens = Math.Clamp(profile.MaxOutputTokens, 1, 32_000),
                RequestTimeoutSeconds = Math.Clamp(profile.RequestTimeoutSeconds, 5, 600),
            });
        }

        var active = profiles.Any(profile =>
            string.Equals(profile.Id, snapshot.ActiveProfileId, StringComparison.OrdinalIgnoreCase))
            ? NormalizeId(snapshot.ActiveProfileId)
            : profiles[0].Id;
        return new AiSettingsSnapshot(active, profiles);
    }

    private static string NormalizeId(string id)
    {
        var value = (id ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0)
        {
            return "default";
        }

        return string.Concat(value.Select(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' ? character : '-'));
    }

    private async Task WriteFileAsync(AiSettingsSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (File.Exists(_path) && IsReparsePoint(_path))
        {
            throw new InvalidOperationException("AI 设置文件是符号链接，已拒绝写入。");
        }

        var file = new SettingsFile(SchemaVersion, snapshot.ActiveProfileId, snapshot.Profiles.ToList());
        var json = JsonSerializer.Serialize(file, JsonOptions);
        // 临时文件带 GUID：并发写同一固定临时名会互相踩（写门内是串行的，这里防的是
        // 与历史残留/外部进程的碰撞），与同工程 FileAiChatSessionStore 的范式对齐。
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, json, cancellationToken);
            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static bool IsReparsePoint(string path) =>
        File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public void Dispose() => _writeGate.Dispose();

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

    private sealed record SettingsFile(
        int Version,
        string ActiveProfileId,
        List<AiProfile> Profiles);
}