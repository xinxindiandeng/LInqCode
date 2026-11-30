using System.Text.Json;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LinqCode.AI.Sessions;

public sealed partial class FileAiChatSessionStore : IAiChatSessionStore, IDisposable
{
    // 路径与读取：id → 文件路径的解析必须配 IsUnderRoot，否则 ../ 能越出会话目录。
    private async Task<AiChatSession?> ReadSessionAsync(
        string path,
        string expectedId,
        CancellationToken cancellationToken)
    {
        var json = await AtomicFile.ReadAllTextAsync(path, cancellationToken);
        var session = JsonSerializer.Deserialize<AiChatSession>(json, JsonOptions);
        if (session is null ||
            !string.Equals(session.Id, expectedId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return NormalizeSession(session);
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

    private static bool IsUnderRoot(string root, string path)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }
}