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
    // 只读查询：工具清单（给模型）、启用中的工具信息（给界面）、每台服务器的状态。
    public async Task<IReadOnlyList<AIFunction>> GetFunctionsAsync(
        CancellationToken cancellationToken)
    {
        var enabled = _settings.Current
            .Where(server => server.Enabled)
            .ToList();
        await RemoveStaleEntriesAsync(enabled, cancellationToken).ConfigureAwait(false);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var functions = new List<AIFunction>();
        foreach (var server in enabled)
        {
            if (functions.Count >= _options.MaxMcpTools)
            {
                break;
            }

            var entry = await EnsureEntryAsync(server, cancellationToken).ConfigureAwait(false);
            if (entry is null)
            {
                continue;
            }

            entry = await EnsureConnectedAsync(entry, server, cancellationToken).ConfigureAwait(false);
            var view = entry.Read();
            if (view.State != AiMcpServerState.Ready)
            {
                continue;
            }

            var fingerprint = Fingerprint(entry.Config);
            foreach (var tool in view.Tools)
            {
                if (functions.Count >= _options.MaxMcpTools)
                {
                    break;
                }

                var qualified = McpToolName.Qualify(entry.Config.Id, tool.Name);
                if (!names.Add(qualified))
                {
                    _logger.LogWarning(
                        "MCP 工具名冲突，已跳过 {Server}/{Tool}",
                        entry.Config.Name,
                        tool.Name);
                    continue;
                }

                functions.Add(new ApprovedMcpFunction(
                    tool.Function,
                    qualified,
                    entry.Config,
                    fingerprint,
                    _approval,
                    _logger,
                    _options.MaxToolResultChars));
            }
        }

        return functions;
    }

    /// <summary>纯查询：只报告已经连上的服务器工具，不会启动任何进程或弹出审批。</summary>
    public Task<IReadOnlyList<AiMcpToolInfo>> GetEnabledToolsAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new List<AiMcpToolInfo>();
        foreach (var server in _settings.Current)
        {
            if (result.Count >= _options.MaxMcpTools)
            {
                break;
            }

            if (!server.Enabled || !TryReadEntry(server, out var view))
            {
                continue;
            }

            if (view!.State != AiMcpServerState.Ready)
            {
                continue;
            }

            result.AddRange(BuildToolInfos(server, view.Tools));
        }

        return Task.FromResult<IReadOnlyList<AiMcpToolInfo>>(result);
    }

    public Task<IReadOnlyList<AiMcpServerStatus>> GetStatusAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new List<AiMcpServerStatus>();
        foreach (var server in _settings.Current)
        {
            var current = TryReadEntry(server, out var view);
            result.Add(new AiMcpServerStatus(
                server.Id,
                server.Name,
                server.Transport,
                server.Enabled,
                current ? view!.State : AiMcpServerState.Stopped,
                current ? view!.Error : null,
                current ? BuildToolInfos(server, view!.Tools) : []));
        }

        return Task.FromResult<IReadOnlyList<AiMcpServerStatus>>(result);
    }
}
