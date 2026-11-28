using LinqCode.Core.Queries;

namespace LinqCode.Abstractions.Execution;

/// <summary>自动保存快照；Path 为 null 表示未命名查询。</summary>
public sealed record RecoverySnapshot(
    string QueryId,
    string? Path,
    DateTimeOffset SavedAt,
    string HeaderXml,
    string Text,
    bool IsDirty)
{
    public static RecoverySnapshot FromDocument(
        string queryId,
        string? path,
        QueryDocument document,
        bool isDirty,
        DateTimeOffset savedAt) =>
        new(queryId, path, savedAt, document.Header.ToHeaderText(), document.Code, isDirty);
}

/// <summary>崩溃恢复：快照落盘、启动恢复与过期清理。</summary>
public interface IRecoveryService
{
    Task SaveAsync(RecoverySnapshot snapshot, CancellationToken cancellationToken);

    Task<IReadOnlyList<RecoverySnapshot>> TryRecoverAsync(CancellationToken cancellationToken);

    Task DeleteAsync(string queryId, CancellationToken cancellationToken);

    /// <summary>用户放弃恢复：保留快照但标记为非脏，7 天后清理。</summary>
    Task DismissAsync(string queryId, CancellationToken cancellationToken);

    void CleanupExpired(DateTimeOffset now, TimeSpan retention);
}
