using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Mcp;

public sealed partial class FileAiMcpSettingsService : IAiMcpSettingsService, IDisposable
{
    // 写入：先归一化再落盘，落盘后触发 Changed，让 MCP 运行时重连。
    public async Task SaveAsync(
        IReadOnlyList<AiMcpServerConfig> servers,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var normalized = NormalizeServers(servers);
        var json = JsonSerializer.Serialize(new McpConfigState(1, normalized.ToList()), JsonOptions);
        if (json.Length > MaxFileBytes)
        {
            throw new InvalidOperationException("MCP 配置超过 1 MB 上限。");
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(FilePath) && PathSafety.IsReparsePoint(FilePath))
            {
                throw new InvalidOperationException("MCP 配置文件是符号链接，已拒绝写入。");
            }

            await AtomicFile.WriteAllTextAsync(FilePath, json, cancellationToken).ConfigureAwait(false);
            _current = normalized;
        }
        finally
        {
            _writeGate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}