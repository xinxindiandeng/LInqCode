using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Sessions;

public sealed partial class FileAiChatSessionStore : IAiChatSessionStore, IDisposable
{
    // 归一化：轮数/字符数/标题长度上限，以及 id 合法性。这里决定了落盘文件能有多大。
    private static AiChatSession NormalizeSession(AiChatSession session)
    {
        var turns = new List<AiChatTurn>();
        var total = 0;
        foreach (var turn in session.Turns ?? [])
        {
            var role = turn.Role?.Trim().ToLowerInvariant();
            if (role is not ("user" or "assistant") ||
                string.IsNullOrWhiteSpace(turn.Content))
            {
                continue;
            }

            var content = turn.Content.Length <= MaxTurnChars
                ? turn.Content
                : turn.Content[..MaxTurnChars];
            if (turns.Count >= MaxTurns)
            {
                break;
            }

            if (total + content.Length > MaxSessionChars && turns.Count > 0)
            {
                break;
            }

            total += content.Length;
            turns.Add(turn with { Role = role, Content = content });
        }

        var created = session.CreatedAt == default ? DateTimeOffset.UtcNow : session.CreatedAt;
        return session with
        {
            Title = NormalizeTitle(session.Title),
            CreatedAt = created,
            UpdatedAt = session.UpdatedAt < created ? created : session.UpdatedAt,
            DocumentId = NormalizeDocumentId(session.DocumentId),
            DocumentTitle = NormalizeDocumentTitle(session.DocumentTitle),
            Turns = turns,
        };
    }

    private static string NormalizeTitle(string? title)
    {
        var value = (title ?? string.Empty)
            .ReplaceLineEndings(" ")
            .Trim();
        if (value.Length == 0)
        {
            return DefaultTitle;
        }

        return value.Length <= MaxTitleChars ? value : value[..MaxTitleChars];
    }

    private static string? NormalizeDocumentId(string? documentId)
    {
        var value = (documentId ?? string.Empty).Trim();
        return value.Length == 0 ? null : value.Length <= 512 ? value : value[..512];
    }

    private static string? NormalizeDocumentTitle(string? documentTitle)
    {
        var value = (documentTitle ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return value.Length == 0 ? null : value.Length <= 160 ? value : value[..160];
    }

    private static bool IsValidId(string id) =>
        id.Length == 32 && Guid.TryParseExact(id, "N", out _);
}