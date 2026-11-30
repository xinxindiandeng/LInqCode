using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Sessions;

public sealed partial class FileAiChatSessionStore : IAiChatSessionStore, IDisposable
{
    // 淘汰：超过 MaxSessions 时按最近使用删最旧的（保留当前会话）。
    private async Task PruneAsync(string currentId, CancellationToken cancellationToken)
    {
        var files = new DirectoryInfo(RootDirectory)
            .EnumerateFiles("*.json")
            .Where(file => !PathSafety.IsReparsePoint(file.FullName))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ToList();
        if (files.Count <= MaxSessions)
        {
            return;
        }

        var active = await GetActiveSessionIdAsync(cancellationToken).ConfigureAwait(false);
        foreach (var file in files.Skip(MaxSessions))
        {
            var id = Path.GetFileNameWithoutExtension(file.Name);
            if (!IsValidId(id) ||
                string.Equals(id, currentId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(id, active, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                file.Delete();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning("清理旧 AI 会话失败 {SessionId}: {Error}", id, exception.Message);
            }
        }
    }

    private sealed record SessionState(string? ActiveId);
}