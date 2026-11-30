using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Mcp;

public sealed partial class FileAiMcpSettingsService : IAiMcpSettingsService, IDisposable
{
    // 归一化：服务器逐个过一遍——名字/命令/id 兜底、参数个数与长度截断、id 去重。安全边界都在这里。
    private static IReadOnlyList<AiMcpServerConfig> NormalizeServers(
        IReadOnlyList<AiMcpServerConfig> servers)
    {
        if (servers.Count > MaxServers)
        {
            throw new InvalidOperationException($"MCP 服务器不能超过 {MaxServers} 个。");
        }

        var result = new List<AiMcpServerConfig>(servers.Count);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var server in servers)
        {
            var normalized = NormalizeServer(server, result.Count);
            if (!ids.Add(normalized.Id))
            {
                throw new InvalidOperationException($"MCP 服务器 ID 重复：{normalized.Id}");
            }

            result.Add(normalized);
        }

        return result;
    }

    private static AiMcpServerConfig NormalizeServer(AiMcpServerConfig? server, int index)
    {
        if (server is null)
        {
            throw new ArgumentException("MCP 服务器配置为空。");
        }

        var name = NormalizeName(server.Name);
        var transport = (server.Transport ?? string.Empty).Trim().ToLowerInvariant();
        if (transport is not (AiMcpTransport.Stdio or AiMcpTransport.Http))
        {
            throw new InvalidOperationException($"不支持的 MCP 传输：{server.Transport}");
        }

        var id = NormalizeId(server.Id, name, index);
        if (transport == AiMcpTransport.Stdio)
        {
            var command = NormalizeCommand(server.Command);
            var arguments = NormalizeArguments(server.Arguments);
            var workingDirectory = (server.WorkingDirectory ?? string.Empty).Trim();
            if (workingDirectory.Length > 0 && workingDirectory.Contains('\0'))
            {
                throw new InvalidOperationException("MCP 工作目录包含非法字符。");
            }

            return new AiMcpServerConfig(
                id,
                name,
                transport,
                command,
                arguments,
                workingDirectory,
                string.Empty,
                server.Enabled);
        }

        var uri = McpEndpointGuard.Validate(server.Endpoint);
        return new AiMcpServerConfig(
            id,
            name,
            transport,
            string.Empty,
            [],
            string.Empty,
            uri.AbsoluteUri,
            server.Enabled);
    }

    private static string NormalizeId(string? id, string name, int index)
    {
        var value = (id ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0)
        {
            value = Slug(name);
            if (value.Length == 0)
            {
                value = "server";
            }

            if (index > 0)
            {
                value += "-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        if (value.Length > 32 ||
            !char.IsAsciiLetterOrDigit(value[0]) ||
            value.Any(character =>
                !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_')))
        {
            throw new InvalidOperationException(
                "MCP 服务器 ID 只能包含小写字母、数字、短横线和下划线，且不超过 32 个字符。");
        }

        return value;
    }

    private static string Slug(string name)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var character in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(character);
            }
            else if (character is ' ' or '-' or '_' && builder.Length > 0 &&
                     builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        return builder.ToString().Trim('-');
    }

    private static string NormalizeName(string? name)
    {
        var value = (name ?? string.Empty).ReplaceLineEndings(" ").Trim();
        if (value.Length == 0)
        {
            return "MCP Server";
        }

        return value.Length <= MaxNameChars ? value : value[..MaxNameChars];
    }

    private static string NormalizeCommand(string? command)
    {
        var value = (command ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            throw new InvalidOperationException("stdio MCP 服务器必须填写启动命令。");
        }

        if (value.Length > MaxCommandChars || value.IndexOfAny(['\0', '\r', '\n']) >= 0)
        {
            throw new InvalidOperationException("MCP 启动命令过长或包含换行。");
        }

        return value;
    }

    private static IReadOnlyList<string> NormalizeArguments(IReadOnlyList<string>? arguments)
    {
        if (arguments is null)
        {
            return [];
        }

        if (arguments.Count > MaxArguments)
        {
            throw new InvalidOperationException($"MCP 启动参数不能超过 {MaxArguments} 个。");
        }

        var result = new List<string>(arguments.Count);
        foreach (var argument in arguments)
        {
            var value = argument ?? string.Empty;
            if (value.Length == 0)
            {
                continue;
            }

            if (value.Length > MaxArgumentChars || value.IndexOfAny(['\0', '\r', '\n']) >= 0)
            {
                throw new InvalidOperationException("MCP 启动参数过长或包含换行。");
            }

            result.Add(value);
        }

        return result;
    }
}