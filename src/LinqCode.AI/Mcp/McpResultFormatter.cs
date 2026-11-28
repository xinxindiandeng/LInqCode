using System.Text;
using System.Text.Json;

namespace LinqCode.AI.Mcp;

/// <summary>把 MCP 工具返回转成纯文本，避免模型直接看到整段协议 JSON。</summary>
/// <remarks>
/// 实测 SDK 2.4 的两条返回路径用的是**两种方言**（端到端测试 <c>McpStdioEndToEndTests</c> 里钉住了这一点）：
/// 成功且只有一块内容时，交出来的是被 <c>JsonSerializer</c> 直接序列化的内容块
/// （<c>{"$type":"text","Text":"..."}</c>）；出错时是按协议字段名序列化的整体
/// （<c>{"isError":true,"content":[...]}</c>）。两种都要认——否则模型看到的是
/// <c>{"$type":"text","Text":"echo:hello"}</c> 这种既费 token 又没有信息的噪音。
/// </remarks>
internal static class McpResultFormatter
{
    public static string Format(object? result, int maxChars)
    {
        var text = FormatCore(result);
        if (text.Length == 0)
        {
            return "(empty result)";
        }

        return text.Length <= maxChars ? text : text[..maxChars] + "…";
    }

    private static string FormatCore(object? result) => result switch
    {
        null => string.Empty,
        string text => FormatSerializedBlock(text) ?? text,
        JsonElement element => FormatElement(element),
        _ => FormatSerializedBlock(JsonSerializer.Serialize(result)) ??
             JsonSerializer.Serialize(result),
    };

    /// <summary>
    /// SDK 会把内容块先序列化成字符串再交出来（<c>{"$type":"text","Text":"..."}</c>）。
    /// 只认这种带 <c>$type</c> 判别器的形态，避免把工具正常返回的 JSON 文本当协议拆开。
    /// </summary>
    private static string? FormatSerializedBlock(string text)
    {
        var trimmed = text.AsSpan().TrimStart();
        if (!trimmed.StartsWith("{\"$type\"", StringComparison.Ordinal) &&
            !trimmed.StartsWith("[{\"$type\"", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            return FormatElement(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string FormatElement(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            return element.GetString() ?? string.Empty;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            var blocks = new StringBuilder();
            AppendBlocks(blocks, element.EnumerateArray());
            return blocks.ToString();
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return element.GetRawText();
        }

        var builder = new StringBuilder();
        if (TryGetProperty(element, "isError", out var isError) &&
            isError.ValueKind == JsonValueKind.True)
        {
            builder.Append("MCP tool error:").Append('\n');
        }

        if (TryGetProperty(element, "content", out var content))
        {
            if (content.ValueKind == JsonValueKind.Array)
            {
                AppendBlocks(builder, content.EnumerateArray());
            }
            else
            {
                AppendContent(builder, content);
            }
        }
        else
        {
            // 单块形态：SDK 直接把唯一的那块内容交出来，外面没有 content 数组。
            AppendContent(builder, element);
        }

        if (TryGetProperty(element, "structuredContent", out var structured) &&
            structured.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            Separate(builder);
            builder.Append("Structured content:").Append('\n');
            builder.Append(structured.GetRawText());
        }

        return builder.Length == 0 ? element.GetRawText() : builder.ToString().TrimEnd();
    }

    private static void AppendBlocks(StringBuilder builder, JsonElement.ArrayEnumerator blocks)
    {
        foreach (var block in blocks)
        {
            AppendContent(builder, block);
        }
    }

    /// <summary>追加一块内容；认不出来时返回 <see langword="false"/>，由调用方回退到原始 JSON。</summary>
    private static bool AppendContent(StringBuilder builder, JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var type = ReadType(item);
        if (string.Equals(type, "text", StringComparison.OrdinalIgnoreCase) &&
            ReadText(item) is { } text)
        {
            Separate(builder);
            builder.Append(text);
            return true;
        }

        if (string.Equals(type, "image", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(type, "audio", StringComparison.OrdinalIgnoreCase))
        {
            Separate(builder);
            builder.Append('[').Append(type).Append(" content omitted]");
            return true;
        }

        return false;
    }

    private static void Separate(StringBuilder builder)
    {
        if (builder.Length > 0 && builder[^1] != '\n')
        {
            builder.Append('\n');
        }
    }

    private static string? ReadType(JsonElement item)
    {
        if (item.TryGetProperty("type", out var type) &&
            type.ValueKind == JsonValueKind.String)
        {
            return type.GetString();
        }

        // 多态序列化用的是 $type 判别器。
        if (item.TryGetProperty("$type", out var discriminator) &&
            discriminator.ValueKind == JsonValueKind.String)
        {
            return discriminator.GetString();
        }

        return null;
    }

    private static string? ReadText(JsonElement item)
    {
        if (item.TryGetProperty("text", out var lower) &&
            lower.ValueKind == JsonValueKind.String)
        {
            return lower.GetString();
        }

        // 反射序列化保留属性原名。
        if (item.TryGetProperty("Text", out var upper) &&
            upper.ValueKind == JsonValueKind.String)
        {
            return upper.GetString();
        }

        return null;
    }

    /// <summary>两种方言的字段名大小写不同，逐一回退。</summary>
    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.TryGetProperty(name, out value))
        {
            return true;
        }

        var alternate = char.IsUpper(name[0])
            ? char.ToLowerInvariant(name[0]) + name[1..]
            : char.ToUpperInvariant(name[0]) + name[1..];
        return element.TryGetProperty(alternate, out value);
    }
}
