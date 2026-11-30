using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Sessions;

public sealed partial class FileAiChatSessionStore : IAiChatSessionStore, IDisposable
{
    // 当前会话指针：单独存一份 state.json，读失败就回落到「没有当前会话」。
    public async Task<string?> GetActiveSessionIdAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(_statePath) || PathSafety.IsReparsePoint(_statePath))
        {
            return null;
        }

        try
        {
            var state = JsonSerializer.Deserialize<SessionState>(
                await AtomicFile.ReadAllTextAsync(_statePath, cancellationToken).ConfigureAwait(false),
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

        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(_statePath) && PathSafety.IsReparsePoint(_statePath))
            {
                throw new InvalidOperationException("会话状态文件是符号链接，已拒绝写入。");
            }

            await AtomicFile.WriteAllTextAsync(
                _statePath,
                JsonSerializer.Serialize(new SessionState(id), JsonOptions),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }
}