using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Semantic;

namespace LinqCode.Abstractions.Ai;

// MCP：传输方式、服务器配置、工具清单、服务器状态与自检结果。
public static class AiMcpTransport
{
    public const string Stdio = "stdio";

    public const string Http = "http";
}

/// <summary>MCP 服务器配置；不保存环境变量或密钥正文，stdio 子进程只继承基础环境。</summary>
public sealed record AiMcpServerConfig(
    string Id,
    string Name,
    string Transport,
    string Command,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    string Endpoint,
    bool Enabled);

public interface IAiMcpSettingsService
{
    string FilePath { get; }

    IReadOnlyList<AiMcpServerConfig> Current { get; }

    event EventHandler? Changed;

    Task SaveAsync(
        IReadOnlyList<AiMcpServerConfig> servers,
        CancellationToken cancellationToken);
}

public enum AiMcpServerState
{
    Stopped,
    Starting,
    Ready,
    Failed,
}

public sealed record AiMcpToolInfo(
    string ServerId,
    string ServerName,
    string Name,
    string QualifiedName,
    string Description,
    bool ReadOnly);

public sealed record AiMcpServerStatus(
    string Id,
    string Name,
    string Transport,
    bool Enabled,
    AiMcpServerState State,
    string? Error,
    IReadOnlyList<AiMcpToolInfo> Tools);

public sealed record AiMcpTestResult(
    bool Success,
    string Message,
    IReadOnlyList<AiMcpToolInfo> Tools);

/// <summary>MCP 运行时端口；启动服务器与每次工具调用都需要显式审批。</summary>
public interface IAiMcpService
{
    Task<IReadOnlyList<AiMcpToolInfo>> GetEnabledToolsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AiMcpServerStatus>> GetStatusAsync(CancellationToken cancellationToken);

    Task<AiMcpTestResult> TestAsync(string serverId, CancellationToken cancellationToken);

    Task ReloadAsync(CancellationToken cancellationToken);

    Task StopAsync(string serverId, CancellationToken cancellationToken);
}
