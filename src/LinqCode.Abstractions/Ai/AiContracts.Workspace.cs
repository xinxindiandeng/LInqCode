using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Semantic;

namespace LinqCode.Abstractions.Ai;

// 工作区：schema 访问、脚本执行、上下文快照、脚本库。都是 AI 侧只读或受控写的入口。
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
