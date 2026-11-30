using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Sessions;

public sealed partial class FileAiChatSessionStore : IAiChatSessionStore, IDisposable
{
    // 列表与读取：摘要从文件头解析，正文按需加载。
    public async Task<IReadOnlyList<AiChatSessionSummary>> ListAsync(
        CancellationToken cancellationToken)
    {
        var result = new List<AiChatSessionSummary>();
        foreach (var path in Directory.EnumerateFiles(RootDirectory, "*.json"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = Path.GetFileNameWithoutExtension(path);
            if (!IsValidId(id) || PathSafety.IsReparsePoint(path))
            {
                continue;
            }

            try
            {
                var info = new FileInfo(path);
                if (info.Length > MaxFileBytes)
                {
                    continue;
                }

                var session = await ReadSessionAsync(path, id, cancellationToken).ConfigureAwait(false);
                if (session is null)
                {
                    continue;
                }

                result.Add(new AiChatSessionSummary(
                    session.Id,
                    session.Title,
                    session.CreatedAt,
                    session.UpdatedAt,
                    session.Turns.Count,
                    session.DocumentId,
                    session.DocumentTitle));
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or JsonException)
            {
                _logger.LogWarning("跳过无法读取的 AI 会话 {SessionId}: {Error}", id, exception.Message);
            }
        }

        return result
            .OrderByDescending(item => item.UpdatedAt)
            .ThenByDescending(item => item.CreatedAt)
            .Take(MaxSessions)
            .ToList();
    }

    public async Task<AiChatSession?> LoadAsync(
        string id,
        CancellationToken cancellationToken)
    {
        if (!IsValidId(id))
        {
            return null;
        }

        var path = Resolve(id);
        if (!File.Exists(path) || PathSafety.IsReparsePoint(path))
        {
            return null;
        }

        var info = new FileInfo(path);
        if (info.Length > MaxFileBytes)
        {
            _logger.LogWarning("AI 会话文件超过上限，已忽略：{SessionId}", id);
            return null;
        }

        try
        {
            return await ReadSessionAsync(path, id, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning("AI 会话读取失败 {SessionId}: {Error}", id, exception.Message);
            return null;
        }
    }
}