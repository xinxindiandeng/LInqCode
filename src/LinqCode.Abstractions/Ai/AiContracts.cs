using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Semantic;

namespace LinqCode.Abstractions.Ai;

public static class AiContract
{
    public const string ModuleId = "lp.ai";

    public const string OpenCommand = "ai.open";

    public const string PanelTarget = "ai";
}

public static class AiContentHash
{
    public static string Compute(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}

public sealed record AiChatRequest(
    string UserMessage,
    string? SystemPrompt = null,
    IReadOnlyList<AiChatMessage>? History = null,
    bool IncludeSelection = true,
    bool IncludeLastRun = true);

public sealed record AiChatMessage(string Role, string Content);

public abstract record AiChatEvent;

public sealed record AiTextDelta(string Text) : AiChatEvent;

public sealed record AiReasoningDelta(string Text) : AiChatEvent;

public sealed record AiToolCallEvent(string ToolName, string ArgumentsJson) : AiChatEvent;

public sealed record AiToolResultEvent(
    string CallId,
    string ToolName,
    bool Success,
    string Summary) : AiChatEvent;

public sealed record AiCompleted(string? FinishReason) : AiChatEvent;

public sealed record AiFailed(string ErrorCode, string Message) : AiChatEvent;

public static class AiErrorCodes
{
    public const string EndpointRejected = "AI001";
    public const string Unauthorized = "AI002";
    public const string RateLimited = "AI003";
    public const string Timeout = "AI004";
    public const string ProviderError = "AI005";
    public const string Cancelled = "AI006";
    public const string ApprovalDenied = "AI007";
    public const string StaleDocument = "AI008";
    public const string RequestTooLarge = "AI009";
    public const string ProtocolError = "AI010";
    public const string Disabled = "AI011";
    public const string ToolFailed = "AI012";
    public const string InvalidRequest = "AI013";
}

public interface IAiAssistant
{
    IAsyncEnumerable<AiChatEvent> SendAsync(
        AiChatRequest request,
        CancellationToken cancellationToken);

    Task<AiEditProposal?> ProposeEditAsync(
        AiEditRequest request,
        CancellationToken cancellationToken);
}

public sealed record AiEditRequest(
    string Instruction,
    string CurrentScript,
    string DocumentId,
    int DocumentVersion,
    string ContentHash);

public sealed record AiEditProposal(
    string DocumentId,
    int BaseVersion,
    string BaseHash,
    string OriginalText,
    string ProposedText,
    IReadOnlyList<AiDiffHunk> Hunks);

/// <summary>行级差异；Start 为 0 基行号，Length 为受影响行数。</summary>
public sealed record AiDiffHunk(
    int OldStart,
    int OldLength,
    int NewStart,
    int NewLength,
    string OldText,
    string NewText);

public interface IAiApprovalPrompt
{
    Task<AiApprovalDecision> RequestAsync(
        AiApprovalRequest request,
        CancellationToken cancellationToken);
}

public sealed record AiApprovalRequest(
    string ToolName,
    string Summary,
    string? Diff,
    bool IsWrite);

public enum AiApprovalDecision
{
    Denied,
    Allowed,
    AllowedForSession,
}

/// <summary>UI 实现的当前脚本文档端口；AI 模块不直接接触编辑器控件。</summary>
public interface IScriptWorkspace
{
    DocumentSnapshot? Current { get; }

    string? DocumentId { get; }

    int Version { get; }

    string ContentHash { get; }

    event EventHandler? Changed;

    Task ApplyTextAsync(string text, CancellationToken cancellationToken);
}

/// <summary>内联编辑提案的落点；接受前重新校验文档版本与哈希。</summary>
public interface IAiEditApplier
{
    event EventHandler<AiEditProposal>? ProposalReady;

    AiEditProposal? Pending { get; }

    Task<AiEditApplyResult> AcceptAsync(
        AiEditProposal proposal,
        CancellationToken cancellationToken);

    void Reject(AiEditProposal proposal);
}

public sealed record AiEditApplyResult(bool Applied, string? ErrorCode = null, string? Message = null);

/// <summary>当前连接的 Schema 摘要端口；由 Shell 用 ISchemaProvider 实现并限制输出长度。</summary>
public interface IAiSchemaAccessor
{
    Task<string> GetSummaryAsync(string? table, CancellationToken cancellationToken);
}

/// <summary>复用现有运行通道执行当前脚本；AI 模块不自行编译或建会话。</summary>
public interface IAiScriptRunner
{
    Task<AiScriptRunResult> RunAsync(CancellationToken cancellationToken);
}

public sealed record AiScriptRunResult(bool Success, string Output, string? ErrorCode = null);

/// <summary>当前编辑器的选区；偏移量用于局部替换提案，行列号仅用于展示。</summary>
public sealed record AiEditorSelection(
    string Text,
    int StartLine,
    int StartColumn,
    int EndLine,
    int EndColumn,
    int StartOffset,
    int Length);

/// <summary>一次请求自动附带的轻量上下文；完整脚本仍由 read_script 按需读取。</summary>
public sealed record AiContextSnapshot(
    string? DocumentId,
    int DocumentVersion,
    AiEditorSelection? Selection,
    string? ConnectionName,
    string? LastRunSummary,
    string? DocumentTitle = null);

public interface IAiContextProvider
{
    Task<AiContextSnapshot> GetSnapshotAsync(
        bool includeSelection,
        bool includeLastRun,
        CancellationToken cancellationToken);
}

public sealed record AiOpenDocument(
    string Id,
    string Title,
    int Length,
    bool IsActive);

public sealed record AiSampleInfo(string Name, string Path, long Length);

/// <summary>只读脚本/示例库端口；路径由 Shell 限定在打开的标签页和内置示例目录内。</summary>
public interface IAiScriptLibrary
{
    Task<IReadOnlyList<AiOpenDocument>> ListOpenDocumentsAsync(CancellationToken cancellationToken);

    Task<string?> ReadDocumentAsync(string documentId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AiSampleInfo>> SearchSamplesAsync(
        string query,
        CancellationToken cancellationToken);

    Task<string?> ReadSampleAsync(string name, CancellationToken cancellationToken);
}

public sealed record AiProfile(
    string Id,
    string Name,
    string Endpoint,
    string Model,
    string KeyReference,
    float? Temperature,
    int MaxOutputTokens,
    int RequestTimeoutSeconds,
    bool Enabled = true);

public sealed record AiSettingsSnapshot(
    string ActiveProfileId,
    IReadOnlyList<AiProfile> Profiles)
{
    public AiProfile? ActiveProfile =>
        Profiles.FirstOrDefault(profile =>
            string.Equals(profile.Id, ActiveProfileId, StringComparison.OrdinalIgnoreCase)) ??
        (Profiles.Count > 0 ? Profiles[0] : null);
}

public sealed record AiConnectionTestResult(bool Success, string Message);

/// <summary>AI 配置端口；密钥正文只通过 ISecretStore 读写，不进入 settings JSON。</summary>
public interface IAiSettingsService
{
    AiSettingsSnapshot Current { get; }

    event EventHandler? Changed;

    Task SaveAsync(AiSettingsSnapshot snapshot, CancellationToken cancellationToken);

    Task SetApiKeyAsync(string profileId, string apiKey, CancellationToken cancellationToken);

    Task<bool> HasApiKeyAsync(string profileId, CancellationToken cancellationToken);

    Task<AiConnectionTestResult> TestAsync(string profileId, CancellationToken cancellationToken);
}

public sealed record AiSkillInfo(
    string Id,
    string Name,
    string Description,
    string Version,
    IReadOnlyList<string> Triggers,
    bool Enabled,
    bool BuiltIn,
    string? Error = null);

/// <summary>技能只提供提示词与只读说明，不加载程序集、不执行脚本。</summary>
public interface IAiSkillCatalog
{
    string RootDirectory { get; }

    Task<IReadOnlyList<AiSkillInfo>> ListAsync(CancellationToken cancellationToken);

    Task<string?> LoadPromptAsync(string skillId, CancellationToken cancellationToken);

    Task SetEnabledAsync(string skillId, bool enabled, CancellationToken cancellationToken);
}

public sealed record AiMemoryInfo(
    string Name,
    long Length,
    bool IsActive,
    DateTimeOffset Modified);

/// <summary>长期记忆端口；实现负责路径沙箱、大小上限、备份与原子写入。</summary>
public interface IAiMemoryStore
{
    string RootDirectory { get; }

    Task<IReadOnlyList<AiMemoryInfo>> ListAsync(CancellationToken cancellationToken);

    Task<string?> ReadAsync(string name, CancellationToken cancellationToken);

    Task<string?> ReadActiveAsync(CancellationToken cancellationToken);

    Task WriteAsync(string name, string content, bool append, CancellationToken cancellationToken);

    Task SetActiveAsync(string name, CancellationToken cancellationToken);

    Task DeleteAsync(string name, CancellationToken cancellationToken);

    int MaxChars { get; }
}

public sealed record AiChatTurn(string Role, string Content, DateTimeOffset CreatedAt);

/// <summary>持久化的会话只保存用户与助手文本；推理、工具参数和工具结果不落盘。</summary>
public sealed record AiChatSession(
    string Id,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? DocumentId,
    string? DocumentTitle,
    IReadOnlyList<AiChatTurn> Turns);

public sealed record AiChatSessionSummary(
    string Id,
    string Title,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int TurnCount,
    string? DocumentId,
    string? DocumentTitle);

/// <summary>会话存储端口；实现负责目录沙箱、原子写入和大小上限。</summary>
public interface IAiChatSessionStore
{
    string RootDirectory { get; }

    Task<IReadOnlyList<AiChatSessionSummary>> ListAsync(CancellationToken cancellationToken);

    Task<AiChatSession?> LoadAsync(string id, CancellationToken cancellationToken);

    Task<AiChatSession> CreateAsync(
        string? title,
        string? documentId,
        string? documentTitle,
        CancellationToken cancellationToken);

    Task SaveAsync(AiChatSession session, CancellationToken cancellationToken);

    Task DeleteAsync(string id, CancellationToken cancellationToken);

    Task<string?> GetActiveSessionIdAsync(CancellationToken cancellationToken);

    Task SetActiveSessionIdAsync(string? id, CancellationToken cancellationToken);
}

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