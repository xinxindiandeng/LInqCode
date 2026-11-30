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
