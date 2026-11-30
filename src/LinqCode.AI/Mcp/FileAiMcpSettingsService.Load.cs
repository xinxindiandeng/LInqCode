using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Mcp;

public sealed partial class FileAiMcpSettingsService : IAiMcpSettingsService, IDisposable
{
    // 读取：文件不存在或损坏就给空表，不让配置问题挡住启动。
    private IReadOnlyList<AiMcpServerConfig> Load()
    {
        if (!File.Exists(FilePath) || PathSafety.IsReparsePoint(FilePath))
        {
            return [];
        }

        try
        {
            var info = new FileInfo(FilePath);
            if (info.Length > MaxFileBytes)
            {
                _logger.LogWarning("MCP 配置超过上限，已忽略。");
                return [];
            }

            var state = JsonSerializer.Deserialize<McpConfigState>(
                AtomicFile.ReadAllText(FilePath),
                JsonOptions);
            if (state?.Servers is null)
            {
                return [];
            }

            var result = new List<AiMcpServerConfig>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var server in state.Servers)
            {
                try
                {
                    var normalized = NormalizeServer(server, result.Count);
                    if (seen.Add(normalized.Id))
                    {
                        result.Add(normalized);
                    }
                }
                catch (Exception exception) when (
                    exception is ArgumentException or InvalidOperationException)
                {
                    _logger.LogWarning("忽略无效 MCP 配置项 {Name}: {Error}", server?.Name, exception.Message);
                }
            }

            return result;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning("MCP 配置读取失败: {Error}", exception.Message);
            return [];
        }
    }
}