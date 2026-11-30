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
public sealed partial class AiMcpService : IAiMcpService, IAsyncDisposable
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

    public async ValueTask DisposeAsync()
    {
        foreach (var entry in await TakeAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            await DisposeEntryAsync(entry, CancellationToken.None).ConfigureAwait(false);
        }

        _gate.Dispose();
        GC.SuppressFinalize(this);
    }
}
