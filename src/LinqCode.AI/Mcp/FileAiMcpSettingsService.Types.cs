using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Mcp;

public sealed partial class FileAiMcpSettingsService : IAiMcpSettingsService, IDisposable
{
    // 文件模型：版本号 + 服务器数组。
    private sealed record McpConfigState(int Version, List<AiMcpServerConfig> Servers);
}