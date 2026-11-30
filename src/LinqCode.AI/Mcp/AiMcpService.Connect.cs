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
    // 建立连接：按配置指纹找/建条目 → 待审批 → 连接 → 握手。审批被拒要回滚条目，所以四段同片。
    private async Task<IReadOnlyList<RuntimeEntry>> TakeAllAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var entries = _entries.Values.ToList();
            _entries.Clear();
            return entries;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>取（或重建）服务器条目；配置指纹变化时旧条目会被替换并要求重新审批。</summary>
    private async Task<RuntimeEntry?> EnsureEntryAsync(
        AiMcpServerConfig server,
        CancellationToken cancellationToken)
    {
        if (_entries.TryGetValue(server.Id, out var existing) &&
            ConfigEquals(existing.Config, server))
        {
            return existing;
        }

        if (_entries.TryRemove(server.Id, out var stale))
        {
            await DisposeEntryAsync(stale, cancellationToken).ConfigureAwait(false);
        }

        var created = new RuntimeEntry(server);
        var winner = _entries.GetOrAdd(server.Id, created);
        if (!ReferenceEquals(winner, created))
        {
            await DisposeEntryAsync(created, cancellationToken).ConfigureAwait(false);
            return winner;
        }

        return created;
    }

    private async Task<RuntimeEntry> EnsureConnectedAsync(
        RuntimeEntry entry,
        AiMcpServerConfig server,
        CancellationToken cancellationToken)
    {
        await entry.ConnectGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var view = entry.Read();
            if (view.State == AiMcpServerState.Ready && ConfigEquals(entry.Config, server))
            {
                return entry;
            }

            var replaced = entry.Reset();
            if (replaced is not null)
            {
                await DisposeConnectionAsync(entry.Config, replaced).ConfigureAwait(false);
            }

            if (!await RequestLaunchAsync(server, cancellationToken).ConfigureAwait(false))
            {
                entry.MarkFailed("启动未获批准。");
                return entry;
            }

            entry.MarkStarting();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.McpConnectTimeout);
            try
            {
                var connection = await _factory.ConnectAsync(server, timeout.Token).ConfigureAwait(false);
                entry.MarkReady(connection, connection.Tools);
                _logger.LogInformation(
                    "MCP 服务器已连接 {Server}（{Transport}），工具数 {Count}",
                    server.Name,
                    server.Transport,
                    connection.Tools.Count);
                return entry;
            }
            catch (OperationCanceledException)
            {
                entry.MarkFailed(cancellationToken.IsCancellationRequested ? "已取消。" : "连接超时。");
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return entry;
            }
            catch (Exception exception)
            {
                var error = Redactor.Redact(exception.Message);
                entry.MarkFailed(error);
                _logger.LogWarning(
                    "MCP 服务器连接失败 {Server}: {Error}",
                    server.Name,
                    error);
                return entry;
            }
        }
        finally
        {
            entry.ConnectGate.Release();
        }
    }

    private async Task<bool> RequestLaunchAsync(
        AiMcpServerConfig server,
        CancellationToken cancellationToken)
    {
        var summary = server.Transport == AiMcpTransport.Http
            ? $"启动 MCP 服务器“{server.Name}”\n传输：HTTP\n端点：{server.Endpoint}"
            : $"启动 MCP 服务器“{server.Name}”\n传输：stdio\n命令：{server.Command} " +
              string.Join(' ', server.Arguments) +
              (string.IsNullOrWhiteSpace(server.WorkingDirectory)
                  ? string.Empty
                  : $"\n工作目录：{server.WorkingDirectory}");
        var decision = await _approval.RequestAsync(
            new AiApprovalRequest(
                $"mcp.start.{server.Id}.{Fingerprint(server)[..8]}",
                summary,
                null,
                IsWrite: true),
            cancellationToken).ConfigureAwait(false);
        if (decision == AiApprovalDecision.Denied)
        {
            _logger.LogWarning("MCP 服务器启动被拒绝 {Server}", server.Name);
            return false;
        }

        return true;
    }
}
