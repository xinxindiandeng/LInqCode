using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LinqCode.PluginHost;

/// <summary>
/// 插件清单签名：对“去掉 signature、对象键按序数排序、无空白”的规范化 JSON
/// 做 SHA-256，再用 RSA（PKCS#1 v1.5）公钥验证。
/// </summary>
public static class PluginSignature
{
    public static string Canonicalize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var document = JsonDocument.Parse(json);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            WriteElement(writer, document.RootElement, isRoot: true);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>验签成功返回 null；失败返回可直接展示的原因。</summary>
    public static string? Verify(string json, string signatureBase64, string publicKeyPem)
    {
        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(signatureBase64);
        }
        catch (FormatException)
        {
            return "signature 不是合法的 base64。";
        }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(publicKeyPem);
            var canonical = Encoding.UTF8.GetBytes(Canonicalize(json));
            return rsa.VerifyData(canonical, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                ? null
                : "签名与清单内容不匹配。";
        }
        catch (CryptographicException ex)
        {
            return $"签名验证失败：{ex.Message}";
        }
        catch (ArgumentException ex)
        {
            return $"信任公钥无效：{ex.Message}";
        }
    }

    private static void WriteElement(Utf8JsonWriter writer, JsonElement element, bool isRoot)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject()
                             .Where(property => !isRoot || !string.Equals(property.Name, "signature", StringComparison.Ordinal))
                             .OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteElement(writer, property.Value, isRoot: false);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteElement(writer, item, isRoot: false);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetRawText());
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
                writer.WriteNullValue();
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }
}
