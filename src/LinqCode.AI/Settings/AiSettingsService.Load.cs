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
    // 读取与归一：缺字段补默认、非法端点丢弃、id 规范化。任何越权端点在这里就被挡掉。
    private AiSettingsSnapshot Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var json = AtomicFile.ReadAllText(_path);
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
}