using System.Security.Cryptography;
using System.Text;

namespace LinqCode.AI.Mcp;

/// <summary>把 MCP 工具名映射为模型函数名：仅保留安全字符，超长时追加哈希保证稳定。</summary>
internal static class McpToolName
{
    private const int MaxLength = 64;

    public static string Qualify(string serverId, string toolName)
    {
        var server = Sanitize(serverId);
        var tool = Sanitize(toolName);
        if (server.Length == 0)
        {
            server = "server";
        }

        if (tool.Length == 0)
        {
            tool = "tool";
        }

        var name = $"mcp_{server}_{tool}".ToLowerInvariant();
        if (name.Length <= MaxLength)
        {
            return name;
        }

        var hash = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(serverId + "\0" + toolName)))[..8];
        var keep = MaxLength - hash.Length - 1;
        return name[..keep].TrimEnd('_') + "_" + hash;
    }

    private static string Sanitize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(
                char.IsAsciiLetterOrDigit(character) || character is '_' or '-'
                    ? character
                    : '_');
        }

        return builder.ToString().Trim('_');
    }
}