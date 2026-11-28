using System.Security.Cryptography;
using System.Text;

namespace LinqCode.Core.Updates;

/// <summary>清单签名：规范化负载 + ECDSA P-256 验签。</summary>
/// <remarks>
/// 签名不覆盖安装包本身，只覆盖清单字段（清单里有安装包的 SHA-256），
/// 所以「校验签名 → 校验包哈希」两步合起来才能挡住篡改。
///
/// 负载格式（发布脚本必须逐字节一致地生成它）：
/// <code>
/// lp-update-manifest-v2\n
/// {version.Length}:{version}\n
/// {channel.Length}:{channel}\n
/// {url.Length}:{url}\n
/// {sha256.Length}:{sha256}\n
/// {notes.Length}:{notes}\n
/// {minVersion.Length}:{minVersion}\n
/// {publishedAt.Length}:{publishedAt}\n
/// {expiresAt.Length}:{expiresAt}\n
/// </code>
/// v2 在 v1 的六个字段后加了发布时间/有效期，防止旧签名清单被无限期重放；
/// 旧客户端不认 v2（有意为之：签名契约变更必须整体升级）。
/// 长度前缀按 UTF-16 码元计数（C# 的 <c>string.Length</c> 与 PowerShell 的
/// <c>$value.Length</c> 同一个口径），这样 notes 里有换行也不会产生歧义；
/// <c>\r</c> 在两端都先剔除，Windows 换行不会让签名失效。
/// </remarks>
public static class UpdateManifestSignature
{
    /// <summary>负载前缀，改格式时一并升级，避免新旧清单互相误认。</summary>
    public const string PayloadVersion = "lp-update-manifest-v2";

    /// <summary>签名算法说明（写进文档与报告）。</summary>
    public const string Algorithm = "ECDSA P-256 / SHA-256（IEEE P1363 r‖s，Base64）";

    /// <summary>构造规范化负载（签名与验签必须用同一份）。</summary>
    public static string BuildSignedPayload(UpdateManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var builder = new StringBuilder(PayloadVersion).Append('\n');
        AppendField(builder, manifest.Version);
        AppendField(builder, manifest.Channel);
        AppendField(builder, manifest.Url);
        AppendField(builder, manifest.Sha256);
        AppendField(builder, manifest.Notes ?? string.Empty);
        AppendField(builder, manifest.MinVersion ?? string.Empty);
        AppendField(builder, manifest.PublishedAt);
        AppendField(builder, manifest.ExpiresAt);
        return builder.ToString();
    }

    /// <summary>用私钥签清单，返回 Base64 签名（发布脚本与测试共用）。</summary>
    public static string Sign(UpdateManifest manifest, ECDsa key)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(key);

        var payload = Encoding.UTF8.GetBytes(BuildSignedPayload(manifest));
        return Convert.ToBase64String(key.SignData(payload, HashAlgorithmName.SHA256));
    }

    /// <summary>用 PEM 公钥（SPKI）验签；失败时给出可展示的原因。</summary>
    public static bool TryVerify(UpdateManifest manifest, string publicKeyPem, out string error)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(publicKeyPem))
        {
            error = "没有更新公钥，无法校验清单签名。";
            return false;
        }

        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(manifest.Signature);
        }
        catch (FormatException)
        {
            error = "signature 不是合法的 Base64。";
            return false;
        }

        using var key = ECDsa.Create();
        try
        {
            key.ImportFromPem(publicKeyPem);
        }
        catch (CryptographicException ex)
        {
            error = $"更新公钥无法解析：{ex.Message}";
            return false;
        }

        // P1363 定长拼接：r 与 s 各占 (KeySize + 7) / 8 字节。不能用 KeySize / 8——
        // P-521 的 KeySize=521 向下取整成 65，但实际每个分量是 66 字节。
        var componentLength = (key.KeySize + 7) / 8;
        var expectedLength = componentLength * 2;
        if (signature.Length != expectedLength)
        {
            error = $"签名长度 {signature.Length} 字节与公钥不匹配（应为 {expectedLength}）。";
            return false;
        }

        var payload = Encoding.UTF8.GetBytes(BuildSignedPayload(manifest));
        if (!key.VerifyData(payload, signature, HashAlgorithmName.SHA256))
        {
            error = "签名与清单内容不匹配（清单可能被改动，或不是用对应私钥签的）。";
            return false;
        }

        return true;
    }

    private static void AppendField(StringBuilder builder, string value)
    {
        var normalized = value.Replace("\r", string.Empty, StringComparison.Ordinal);
        builder.Append(normalized.Length).Append(':').Append(normalized).Append('\n');
    }
}
