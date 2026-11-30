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
    // 生命周期：自检、整体重载、单台停止、清理过期条目、释放连接。连接只在连接池里出现一次，释放必须配套。
    public async Task<AiMcpTestResult> TestAsync(
        string serverId,
        CancellationToken cancellationToken)
    {
        var server = _settings.Current.FirstOrDefault(item =>
            string.Equals(item.Id, serverId, StringComparison.OrdinalIgnoreCase));
        if (server is null)
        {
            return new AiMcpTestResult(false, "未找到 MCP 服务器配置。", []);
        }

        if (TryReadEntry(server, out var view) &&
            view!.State == AiMcpServerState.Ready)
        {
            var cached = BuildToolInfos(server, view.Tools);
            return new AiMcpTestResult(true, $"已连接，共 {cached.Count} 个工具。", cached);
        }

        if (!await RequestLaunchAsync(server, cancellationToken).ConfigureAwait(false))
        {
            return new AiMcpTestResult(false, "启动未获批准。", []);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.McpConnectTimeout);
        IMcpConnection? connection = null;
        try
        {
            connection = await _factory.ConnectAsync(server, timeout.Token).ConfigureAwait(false);
            var tools = BuildToolInfos(server, connection.Tools);
            _logger.LogInformation(
                "MCP 测试连接成功 {Server}，工具数 {Count}",
                server.Name,
                tools.Count);
            return new AiMcpTestResult(true, $"连接成功，共 {tools.Count} 个工具。", tools);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AiMcpTestResult(false, "连接超时。", []);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                "MCP 测试连接失败 {Server}: {Error}",
                server.Name,
                Redactor.Redact(exception.Message));
            return new AiMcpTestResult(
                false,
                "连接失败：" + Redactor.Redact(exception.Message),
                []);
        }
        finally
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public async Task ReloadAsync(CancellationToken cancellationToken)
    {
        foreach (var entry in await TakeAllAsync(cancellationToken).ConfigureAwait(false))
        {
            await DisposeEntryAsync(entry, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task StopAsync(string serverId, CancellationToken cancellationToken)
    {
        if (_entries.TryRemove(serverId, out var entry))
        {
            await DisposeEntryAsync(entry, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task RemoveStaleEntriesAsync(
        IReadOnlyList<AiMcpServerConfig> enabled,
        CancellationToken cancellationToken)
    {
        var ids = enabled.Select(server => server.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = new List<RuntimeEntry>();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var pair in _entries)
            {
                if (ids.Contains(pair.Key))
                {
                    continue;
                }

                if (_entries.TryRemove(pair.Key, out var entry))
                {
                    removed.Add(entry);
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        foreach (var entry in removed)
        {
            await DisposeEntryAsync(entry, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DisposeEntryAsync(RuntimeEntry entry, CancellationToken cancellationToken)
    {
        // 与连接流程互斥：连接进行到一半时不能被拆掉，否则会把刚建好的子进程漏掉。
        await entry.ConnectGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var connection = entry.Reset();
            if (connection is not null)
            {
                await DisposeConnectionAsync(entry.Config, connection).ConfigureAwait(false);
            }
        }
        finally
        {
            entry.ConnectGate.Release();
        }
    }

    private async Task DisposeConnectionAsync(AiMcpServerConfig config, IMcpConnection connection)
    {
        try
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(
                "关闭 MCP 连接时出错 {Server}: {Error}",
                config.Name,
                exception.Message);
        }
    }
}
