using System.Text.Json;

namespace LinqCode.Core.Updates;

/// <summary>
/// 更新清单的内容，字段与运维手册第 2 节一一对应。
/// </summary>
/// <remarks>
/// 清单是发布侧（<c>scripts/release-common.ps1</c> 的 <c>New-UpdateManifest</c>）与客户端校验之间的唯一契约，
/// 所以解析放在内核而不是脚本里：脚本只能证明「自己签得出来」，只有程序自己验过
/// 才算「客户端收得到、验得过」。
/// </remarks>
public sealed record UpdateManifest
{
    /// <summary>新版本号（SemVer，允许 <c>-beta</c> 这类预发布段）。</summary>
    public required string Version { get; init; }

    /// <summary>发布通道：<c>stable</c> 或 <c>beta</c>。</summary>
    public required string Channel { get; init; }

    /// <summary>安装包下载地址（便携 zip）。</summary>
    public required string Url { get; init; }

    /// <summary>安装包的 SHA-256（小写十六进制）。</summary>
    public required string Sha256 { get; init; }

    /// <summary>清单签名（Base64，ECDSA P-256 / SHA-256，IEEE P1363 的 r‖s）。</summary>
    public required string Signature { get; init; }

    /// <summary>发布说明，单行或带换行的自由文本。</summary>
    public string Notes { get; init; } = string.Empty;

    /// <summary>低于该版本必须升级才能继续；为空表示不强制。</summary>
    public string? MinVersion { get; init; }

    /// <summary>发布时间（ISO-8601 "O" 格式，UTC）。</summary>
    public required string PublishedAt { get; init; }

    /// <summary>清单有效期截止（ISO-8601 "O" 格式，UTC）。过期清单即使签名有效也拒绝安装。</summary>
    public required string ExpiresAt { get; init; }
}

/// <summary>清单读取：字段完整性与格式校验，任何一条不满足都拒绝整份清单。</summary>
public static class UpdateManifestReader
{
    /// <summary>稳定通道的名字（与 <c>updates.channel</c> 取值一致）。</summary>
    public const string StableChannel = "stable";

    /// <summary>预览通道的名字。</summary>
    public const string BetaChannel = "beta";

    /// <summary>读取并校验清单；失败时 <paramref name="error"/> 给出可直接展示的原因。</summary>
    public static bool TryRead(string json, out UpdateManifest? manifest, out string error)
    {
        manifest = null;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(json))
        {
            error = "清单为空。";
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            error = $"清单不是合法 JSON：{ex.Message}";
            return false;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "清单根节点不是对象。";
                return false;
            }

            var root = document.RootElement;
            if (!TryTakeRequired(root, "version", out var version, out error)
                || !TryTakeRequired(root, "channel", out var channel, out error)
                || !TryTakeRequired(root, "url", out var url, out error)
                || !TryTakeRequired(root, "sha256", out var sha256, out error)
                || !TryTakeRequired(root, "signature", out var signature, out error)
                || !TryTakeRequired(root, "publishedAt", out var publishedAt, out error)
                || !TryTakeRequired(root, "expiresAt", out var expiresAt, out error))
            {
                return false;
            }

            if (!UpdateVersion.TryParse(version, out _))
            {
                error = $"版本号不是合法 SemVer：{version}";
                return false;
            }

            if (!IsKnownChannel(channel))
            {
                error = $"未知通道：{channel}（只接受 {StableChannel} / {BetaChannel}）";
                return false;
            }

            if (!IsHttpUrl(url))
            {
                error = $"下载地址必须是 http/https 绝对地址：{url}";
                return false;
            }

            if (!IsSha256Hex(sha256))
            {
                error = $"sha256 必须是 64 位十六进制：{sha256}";
                return false;
            }

            if (!IsBase64(signature))
            {
                error = "signature 不是合法的 Base64。";
                return false;
            }

            var notes = TakeOptional(root, "notes") ?? string.Empty;
            var minVersion = TakeOptional(root, "minVersion");
            if (minVersion is not null && !UpdateVersion.TryParse(minVersion, out _))
            {
                error = $"minVersion 不是合法 SemVer：{minVersion}";
                return false;
            }

            if (!DateTimeOffset.TryParse(publishedAt, out var published)
                || !DateTimeOffset.TryParse(expiresAt, out var expires))
            {
                error = $"publishedAt/expiresAt 不是合法时间戳：{publishedAt} / {expiresAt}";
                return false;
            }

            if (expires <= published)
            {
                error = "expiresAt 必须晚于 publishedAt。";
                return false;
            }

            manifest = new UpdateManifest
            {
                Version = version,
                Channel = channel,
                Url = url,
                Sha256 = sha256.ToLowerInvariant(),
                Signature = signature,
                Notes = notes,
                MinVersion = minVersion,
                PublishedAt = publishedAt,
                ExpiresAt = expiresAt,
            };
            return true;
        }
    }

    /// <summary>通道是否在本版支持范围内。</summary>
    public static bool IsKnownChannel(string channel) =>
        string.Equals(channel, StableChannel, StringComparison.OrdinalIgnoreCase)
        || string.Equals(channel, BetaChannel, StringComparison.OrdinalIgnoreCase);

    private static bool TryTakeRequired(JsonElement root, string name, out string value, out string error)
    {
        value = string.Empty;
        error = string.Empty;
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            error = $"清单缺字段 {name}（或类型不是字符串）。";
            return false;
        }

        value = element.GetString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            error = $"清单字段 {name} 为空。";
            return false;
        }

        return true;
    }

    private static string? TakeOptional(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return element.GetString();
    }

    private static bool IsHttpUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static bool IsSha256Hex(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsBase64(string value)
    {
        var buffer = new byte[(value.Length * 3 / 4) + 3];
        return Convert.TryFromBase64String(value, buffer, out _);
    }
}
