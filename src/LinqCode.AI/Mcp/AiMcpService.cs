using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Approval;
using LinqCode.AI.Safety;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace LinqCode.AI.Mcp;

/// <summary>
/// MCP 连接按需启动：启用只是候选，首次使用先请求启动授权；每次工具调用再单独审批。
/// 单个服务器失败只影响自身，不阻断内置工具或聊天。
/// </summary>
/// <remarks>
/// 锁的边界（审计 §6.1 / §6.2）：
/// <list type="bullet">
/// <item>状态查询（<see cref="GetStatusAsync"/> / <see cref="GetEnabledToolsAsync"/>）只读快照，
/// 既不持全局锁也不触发连接——UI 一打开面板就弹启动审批是很难解释的行为。</item>
/// <item>全局锁只在增删字典项时短暂持有；等待用户审批、建立连接（最长 15s）都在锁外，
/// 否则审批对话框会把状态查询一起堵死。</item>
/// <item>同一服务器的并发连接由 <see cref="RuntimeEntry.ConnectGate"/> 串行化。</item>
/// </list>
/// </remarks>
public sealed class AiMcpService : IAiMcpService, IAsyncDisposable
{
    private readonly IAiMcpSettingsService _settings;
    private readonly ApprovalGate _approval;
    private readonly IMcpConnectionFactory _factory;
    private readonly AiModuleOptions _options;
    private readonly ILogger<AiMcpService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, RuntimeEntry> _entries =
        new(StringComparer.OrdinalIgnoreCase);

    internal AiMcpService(
        IAiMcpSettingsService settings,
        ApprovalGate approval,
        IMcpConnectionFactory factory,
        AiModuleOptions options,
        ILogger<AiMcpService> logger)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _approval = approval ?? throw new ArgumentNullException(nameof(approval));
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<IReadOnlyList<AIFunction>> GetFunctionsAsync(
        CancellationToken cancellationToken)
    {
        var enabled = _settings.Current
            .Where(server => server.Enabled)
            .ToList();
        await RemoveStaleEntriesAsync(enabled, cancellationToken);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var functions = new List<AIFunction>();
        foreach (var server in enabled)
        {
            if (functions.Count >= _options.MaxMcpTools)
            {
                break;
            }

            var entry = await EnsureEntryAsync(server, cancellationToken);
            if (entry is null)
            {
                continue;
            }

            entry = await EnsureConnectedAsync(entry, server, cancellationToken);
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

        if (!await RequestLaunchAsync(server, cancellationToken))
        {
            return new AiMcpTestResult(false, "启动未获批准。", []);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_options.McpConnectTimeout);
        IMcpConnection? connection = null;
        try
        {
            connection = await _factory.ConnectAsync(server, timeout.Token);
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
                await connection.DisposeAsync();
            }
        }
    }

    public async Task ReloadAsync(CancellationToken cancellationToken)
    {
        foreach (var entry in await TakeAllAsync(cancellationToken))
        {
            await DisposeEntryAsync(entry, cancellationToken);
        }
    }

    public async Task StopAsync(string serverId, CancellationToken cancellationToken)
    {
        if (_entries.TryRemove(serverId, out var entry))
        {
            await DisposeEntryAsync(entry, cancellationToken);
        }
    }

    private async Task<IReadOnlyList<RuntimeEntry>> TakeAllAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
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
            await DisposeEntryAsync(stale, cancellationToken);
        }

        var created = new RuntimeEntry(server);
        var winner = _entries.GetOrAdd(server.Id, created);
        if (!ReferenceEquals(winner, created))
        {
            await DisposeEntryAsync(created, cancellationToken);
            return winner;
        }

        return created;
    }

    private async Task<RuntimeEntry> EnsureConnectedAsync(
        RuntimeEntry entry,
        AiMcpServerConfig server,
        CancellationToken cancellationToken)
    {
        await entry.ConnectGate.WaitAsync(cancellationToken);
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
                await DisposeConnectionAsync(entry.Config, replaced);
            }

            if (!await RequestLaunchAsync(server, cancellationToken))
            {
                entry.MarkFailed("启动未获批准。");
                return entry;
            }

            entry.MarkStarting();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.McpConnectTimeout);
            try
            {
                var connection = await _factory.ConnectAsync(server, timeout.Token);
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
            cancellationToken);
        if (decision == AiApprovalDecision.Denied)
        {
            _logger.LogWarning("MCP 服务器启动被拒绝 {Server}", server.Name);
            return false;
        }

        return true;
    }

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

    private async Task RemoveStaleEntriesAsync(
        IReadOnlyList<AiMcpServerConfig> enabled,
        CancellationToken cancellationToken)
    {
        var ids = enabled.Select(server => server.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = new List<RuntimeEntry>();
        await _gate.WaitAsync(cancellationToken);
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
            await DisposeEntryAsync(entry, cancellationToken);
        }
    }

    private async Task DisposeEntryAsync(RuntimeEntry entry, CancellationToken cancellationToken)
    {
        // 与连接流程互斥：连接进行到一半时不能被拆掉，否则会把刚建好的子进程漏掉。
        await entry.ConnectGate.WaitAsync(cancellationToken);
        try
        {
            var connection = entry.Reset();
            if (connection is not null)
            {
                await DisposeConnectionAsync(entry.Config, connection);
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
            await connection.DisposeAsync();
        }
        catch (Exception exception)
        {
            _logger.LogDebug(
                "关闭 MCP 连接时出错 {Server}: {Error}",
                config.Name,
                exception.Message);
        }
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

    public async ValueTask DisposeAsync()
    {
        foreach (var entry in await TakeAllAsync(CancellationToken.None))
        {
            await DisposeEntryAsync(entry, CancellationToken.None);
        }

        _gate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>单个服务器的运行时条目；状态字段可被任意线程并发读取，因此用内部锁保护。</summary>
    private sealed class RuntimeEntry
    {
        private readonly object _sync = new();
        private IMcpConnection? _connection;
        private AiMcpServerState _state = AiMcpServerState.Stopped;
        private string? _error;
        private IReadOnlyList<McpConnectionTool> _tools = [];

        public RuntimeEntry(AiMcpServerConfig config)
        {
            Config = config;
        }

        public AiMcpServerConfig Config { get; }

        public SemaphoreSlim ConnectGate { get; } = new(1, 1);

        public EntryView Read()
        {
            lock (_sync)
            {
                return new EntryView(_state, _error, _tools);
            }
        }

        public void MarkStarting()
        {
            lock (_sync)
            {
                _state = AiMcpServerState.Starting;
                _error = null;
            }
        }

        public void MarkReady(IMcpConnection connection, IReadOnlyList<McpConnectionTool> tools)
        {
            lock (_sync)
            {
                _connection = connection;
                _tools = tools;
                _state = AiMcpServerState.Ready;
                _error = null;
            }
        }

        public void MarkFailed(string error)
        {
            lock (_sync)
            {
                _state = AiMcpServerState.Failed;
                _error = error;
                _tools = [];
            }
        }

        /// <summary>清空状态并交出旧连接，由调用方在锁外释放。</summary>
        public IMcpConnection? Reset()
        {
            lock (_sync)
            {
                var connection = _connection;
                _connection = null;
                _tools = [];
                _state = AiMcpServerState.Stopped;
                _error = null;
                return connection;
            }
        }
    }

    private sealed record EntryView(
        AiMcpServerState State,
        string? Error,
        IReadOnlyList<McpConnectionTool> Tools);
}
