using System.Text;
using System.Text.Json;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Queries;

namespace LinqCode.Runtime.QueryFiles;

/// <summary>把未保存的查询写入 %LOCALAPPDATA%\LinqCode\Recovery，启动时可提示恢复。</summary>
public sealed class RecoveryService : IRecoveryService, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _directory;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public RecoveryService(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = directory;
    }

    public async Task SaveAsync(RecoverySnapshot snapshot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ValidateId(snapshot.QueryId);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_directory);
            var path = PathFor(snapshot.QueryId);
            // 唯一临时名：同一个查询多开窗口时不会互相踩到同一个 .tmp。
            var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            var json = JsonSerializer.Serialize(ToDto(snapshot), SerializerOptions);
            try
            {
                await File.WriteAllTextAsync(temp, json, new UTF8Encoding(false), cancellationToken)
                    .ConfigureAwait(false);
                File.Move(temp, path, overwrite: true);
            }
            finally
            {
                // 替换失败（文件被占用等）也要清掉临时文件，否则它在恢复目录里越积越多。
                if (File.Exists(temp))
                {
                    try
                    {
                        File.Delete(temp);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // 清理失败不影响本次保存的结果。
                    }
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<RecoverySnapshot>> TryRecoverAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(_directory))
            {
                return Array.Empty<RecoverySnapshot>();
            }

            var snapshots = new List<RecoverySnapshot>();
            foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var snapshot = TryRead(file);
                if (snapshot is null)
                {
                    TryDelete(file);
                    continue;
                }

                if (!snapshot.IsDirty || !ShouldRecover(snapshot))
                {
                    continue;
                }

                snapshots.Add(snapshot);
            }

            return snapshots.OrderByDescending(snapshot => snapshot.SavedAt).ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteAsync(string queryId, CancellationToken cancellationToken)
    {
        ValidateId(queryId);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = PathFor(queryId);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DismissAsync(string queryId, CancellationToken cancellationToken)
    {
        ValidateId(queryId);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = PathFor(queryId);
            var snapshot = File.Exists(path) ? TryRead(path) : null;
            if (snapshot is null)
            {
                return;
            }

            var dismissed = snapshot with { IsDirty = false, SavedAt = DateTimeOffset.Now };
            var json = JsonSerializer.Serialize(ToDto(dismissed), SerializerOptions);

            // 与 SaveAsync 同口径走原子写：直写时若进程刚好在这里崩，留下的半截 JSON
            // 会让下次启动的 TryRecoverAsync 把它当损坏快照丢掉，用户就白丢一次恢复机会。
            await AtomicFile.WriteAllTextAsync(path, json, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void CleanupExpired(DateTimeOffset now, TimeSpan retention)
    {
        if (!Directory.Exists(_directory))
        {
            return;
        }

        var threshold = now - retention;
        foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
        {
            var snapshot = TryRead(file);
            var savedAt = snapshot?.SavedAt ?? new DateTimeOffset(File.GetLastWriteTimeUtc(file));
            if (savedAt < threshold)
            {
                TryDelete(file);
            }
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
    }

    private static bool ShouldRecover(RecoverySnapshot snapshot)
    {
        if (string.IsNullOrEmpty(snapshot.Path))
        {
            return true;
        }

        var file = new FileInfo(snapshot.Path);
        return !file.Exists || file.LastWriteTimeUtc < snapshot.SavedAt.UtcDateTime;
    }

    private string PathFor(string queryId) => Path.Combine(_directory, queryId + ".json");

    private static RecoverySnapshot? TryRead(string path)
    {
        try
        {
            var json = AtomicFile.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<SnapshotDto>(json, SerializerOptions);
            if (dto is null || string.IsNullOrEmpty(dto.QueryId))
            {
                return null;
            }

            return new RecoverySnapshot(
                dto.QueryId,
                dto.Path,
                dto.SavedAt,
                dto.Header ?? string.Empty,
                dto.Text ?? string.Empty,
                dto.IsDirty);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static SnapshotDto ToDto(RecoverySnapshot snapshot) => new()
    {
        Version = 1,
        QueryId = snapshot.QueryId,
        Path = snapshot.Path,
        SavedAt = snapshot.SavedAt,
        Header = snapshot.HeaderXml,
        Text = snapshot.Text,
        IsDirty = snapshot.IsDirty,
    };

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void ValidateId(string queryId)
    {
        if (string.IsNullOrWhiteSpace(queryId) ||
            queryId.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_'))
        {
            throw new ArgumentException("无效的查询 ID。", nameof(queryId));
        }
    }

    private sealed class SnapshotDto
    {
        public int Version { get; set; }

        public string QueryId { get; set; } = string.Empty;

        public string? Path { get; set; }

        public DateTimeOffset SavedAt { get; set; }

        public string? Header { get; set; }

        public string? Text { get; set; }

        public bool IsDirty { get; set; }
    }
}
