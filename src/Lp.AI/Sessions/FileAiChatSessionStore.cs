using System.Text.Json;
using Lp.Abstractions.Ai;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lp.AI.Sessions;

/// <summary>
/// 会话按 GUID 存放在独立目录，原子替换写入；只接受 user/assistant 文本，推理与工具数据永不落盘。
/// </summary>
public sealed class FileAiChatSessionStore : IAiChatSessionStore, IDisposable
{
    private const int MaxSessions = 200;
    private const int MaxTurns = 400;
    private const int MaxTurnChars = 64 * 1024;
    private const int MaxSessionChars = 512 * 1024;
    private const int MaxTitleChars = 80;
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private const string DefaultTitle = "Session";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly ILogger<FileAiChatSessionStore> _logger;
    private readonly string _statePath;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public FileAiChatSessionStore(
        AiModuleOptions options,
        ILogger<FileAiChatSessionStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        RootDirectory = Path.Combine(options.DataRoot, "sessions");
        _statePath = Path.Combine(options.DataRoot, "sessions-state.json");
        Directory.CreateDirectory(RootDirectory);
        _logger = logger ?? NullLogger<FileAiChatSessionStore>.Instance;
    }

    public string RootDirectory { get; }

    public async Task<IReadOnlyList<AiChatSessionSummary>> ListAsync(
        CancellationToken cancellationToken)
    {
        var result = new List<AiChatSessionSummary>();
        foreach (var path in Directory.EnumerateFiles(RootDirectory, "*.json"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var id = Path.GetFileNameWithoutExtension(path);
            if (!IsValidId(id) || IsReparsePoint(path))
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

                var session = await ReadSessionAsync(path, id, cancellationToken);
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
        if (!File.Exists(path) || IsReparsePoint(path))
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
            return await ReadSessionAsync(path, id, cancellationToken);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning("AI 会话读取失败 {SessionId}: {Error}", id, exception.Message);
            return null;
        }
    }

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
        await SaveAsync(session, cancellationToken);
        await SetActiveSessionIdAsync(session.Id, cancellationToken);
        await PruneAsync(session.Id, cancellationToken);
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

        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(path) && IsReparsePoint(path))
            {
                throw new InvalidOperationException("会话文件是符号链接，已拒绝写入。");
            }

            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, json, cancellationToken);
            File.Move(temporary, path, overwrite: true);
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
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(path) && !IsReparsePoint(path))
            {
                File.Delete(path);
            }

            var temporary = path + ".tmp";
            if (File.Exists(temporary) && !IsReparsePoint(temporary))
            {
                File.Delete(temporary);
            }
        }
        finally
        {
            _writeGate.Release();
        }

        if (string.Equals(await GetActiveSessionIdAsync(cancellationToken), id, StringComparison.Ordinal))
        {
            await SetActiveSessionIdAsync(null, cancellationToken);
        }
    }

    public async Task<string?> GetActiveSessionIdAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_statePath) || IsReparsePoint(_statePath))
        {
            return null;
        }

        try
        {
            var state = JsonSerializer.Deserialize<SessionState>(
                await File.ReadAllTextAsync(_statePath, cancellationToken),
                JsonOptions);
            return state?.ActiveId is { } id && IsValidId(id) && File.Exists(Resolve(id))
                ? id
                : null;
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning("AI 会话活动指针读取失败: {Error}", exception.Message);
            return null;
        }
    }

    public async Task SetActiveSessionIdAsync(
        string? id,
        CancellationToken cancellationToken)
    {
        if (id is not null && !IsValidId(id))
        {
            throw new ArgumentException("会话 ID 无效。", nameof(id));
        }

        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(_statePath) && IsReparsePoint(_statePath))
            {
                throw new InvalidOperationException("会话状态文件是符号链接，已拒绝写入。");
            }

            var temporary = _statePath + ".tmp";
            await File.WriteAllTextAsync(
                temporary,
                JsonSerializer.Serialize(new SessionState(id), JsonOptions),
                cancellationToken);
            File.Move(temporary, _statePath, overwrite: true);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<AiChatSession?> ReadSessionAsync(
        string path,
        string expectedId,
        CancellationToken cancellationToken)
    {
        var json = await File.ReadAllTextAsync(path, cancellationToken);
        var session = JsonSerializer.Deserialize<AiChatSession>(json, JsonOptions);
        if (session is null ||
            !string.Equals(session.Id, expectedId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return NormalizeSession(session);
    }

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

    private string Resolve(string id)
    {
        var path = Path.GetFullPath(Path.Combine(RootDirectory, id + ".json"));
        if (!IsUnderRoot(RootDirectory, path))
        {
            throw new InvalidOperationException("会话路径越界。");
        }

        return path;
    }

    private async Task PruneAsync(string currentId, CancellationToken cancellationToken)
    {
        var files = new DirectoryInfo(RootDirectory)
            .EnumerateFiles("*.json")
            .Where(file => !IsReparsePoint(file.FullName))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ToList();
        if (files.Count <= MaxSessions)
        {
            return;
        }

        var active = await GetActiveSessionIdAsync(cancellationToken);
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

    private static bool IsUnderRoot(string root, string path)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReparsePoint(string path) =>
        File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public void Dispose() => _writeGate.Dispose();

    private sealed record SessionState(string? ActiveId);
}