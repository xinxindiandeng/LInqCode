using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Sessions;

public sealed partial class FileAiChatSessionStore : IAiChatSessionStore, IDisposable
{
    // 增删改：都走同一条写闸门，避免并发写坏索引。
    public async Task<AiChatSession> CreateAsync(
        string? title,
        string? documentId,
        string? documentTitle,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var session = new AiChatSession(
            Guid.NewGuid().ToString("N"),
            NormalizeTitle(title),
            now,
            now,
            NormalizeDocumentId(documentId),
            NormalizeDocumentTitle(documentTitle),
            []);
        await SaveAsync(session, cancellationToken).ConfigureAwait(false);
        await SetActiveSessionIdAsync(session.Id, cancellationToken).ConfigureAwait(false);
        await PruneAsync(session.Id, cancellationToken).ConfigureAwait(false);
        return session;
    }

    public async Task SaveAsync(AiChatSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!IsValidId(session.Id))
        {
            throw new ArgumentException("会话 ID 无效。", nameof(session));
        }

        var normalized = NormalizeSession(session);
        var path = Resolve(normalized.Id);
        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        if (json.Length > MaxFileBytes)
        {
            throw new InvalidOperationException("会话内容超过存储上限，请新建会话继续。");
        }

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(path) && PathSafety.IsReparsePoint(path))
            {
                throw new InvalidOperationException("会话文件是符号链接，已拒绝写入。");
            }

            await AtomicFile.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        if (!IsValidId(id))
        {
            return;
        }

        var path = Resolve(id);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(path) && !PathSafety.IsReparsePoint(path))
            {
                File.Delete(path);
            }

            var temporary = path + ".tmp";
            if (File.Exists(temporary) && !PathSafety.IsReparsePoint(temporary))
            {
                File.Delete(temporary);
            }
        }
        finally
        {
            _writeGate.Release();
        }

        if (string.Equals(await GetActiveSessionIdAsync(cancellationToken).ConfigureAwait(false), id, StringComparison.Ordinal))
        {
            await SetActiveSessionIdAsync(null, cancellationToken).ConfigureAwait(false);
        }
    }
}