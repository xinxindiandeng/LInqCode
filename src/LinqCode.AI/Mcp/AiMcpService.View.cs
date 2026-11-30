using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Approval;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LinqCode.AI.Mcp;

public sealed partial class AiMcpService : IAiMcpService, IAsyncDisposable
{
    // 视图与判定：工具信息快照、条目只读视图、配置等价、配置指纹。
    private static IReadOnlyList<AiMcpToolInfo> BuildToolInfos(
        AiMcpServerConfig server,
        IReadOnlyList<McpConnectionTool> tools) =>
        tools
            .Select(tool => new AiMcpToolInfo(
                server.Id,
                server.Name,
                tool.Name,
                McpToolName.Qualify(server.Id, tool.Name),
                tool.Description,
                tool.ReadOnly))
            .ToList();

    private bool TryReadEntry(AiMcpServerConfig server, out EntryView? view)
    {
        view = null;
        if (!_entries.TryGetValue(server.Id, out var entry) ||
            !ConfigEquals(entry.Config, server))
        {
            return false;
        }

        view = entry.Read();
        return true;
    }

    private static bool ConfigEquals(AiMcpServerConfig left, AiMcpServerConfig right) =>
        string.Equals(left.Id, right.Id, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.Name, right.Name, StringComparison.Ordinal) &&
        string.Equals(left.Transport, right.Transport, StringComparison.Ordinal) &&
        string.Equals(left.Command, right.Command, StringComparison.Ordinal) &&
        string.Equals(left.WorkingDirectory, right.WorkingDirectory, StringComparison.Ordinal) &&
        string.Equals(left.Endpoint, right.Endpoint, StringComparison.Ordinal) &&
        left.Enabled == right.Enabled &&
        left.Arguments.SequenceEqual(right.Arguments, StringComparer.Ordinal);

    internal static string Fingerprint(AiMcpServerConfig server)
    {
        var text = string.Join('\0',
            server.Id,
            server.Transport,
            server.Command,
            string.Join('\u001f', server.Arguments),
            server.WorkingDirectory,
            server.Endpoint);
        return Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
