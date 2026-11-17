using System.Text.Json;
using Lp.Abstractions.Ai;

namespace Lp.AI.Memory;

/// <summary>
/// 长期记忆：Markdown 文件 + 活动记忆指针；写入前备份、原子替换，并限制在专用目录内。
/// </summary>
public sealed class FileAiMemoryStore : IAiMemoryStore, IDisposable
{
    private const string DefaultName = "main";

    /// <summary>单份记忆文件的读取上限；写入侧另有 <see cref="MaxChars"/> 的字符限额。</summary>
    private const long MaxFileBytes = 1024 * 1024;
    private readonly AiModuleOptions _options;
    private readonly string _activePath;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public FileAiMemoryStore(AiModuleOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        RootDirectory = Path.Combine(options.DataRoot, "memory");
        _activePath = Path.Combine(options.DataRoot, "memory-active.json");
        Directory.CreateDirectory(RootDirectory);
        EnsureDefault();
    }

    public string RootDirectory { get; }

    public int MaxChars => _options.MaxMemoryChars;

    public Task<IReadOnlyList<AiMemoryInfo>> ListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var active = ReadActiveName();
        var result = new List<AiMemoryInfo>();
        foreach (var path in Directory.EnumerateFiles(RootDirectory, "*.md").Order(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(path);
            if (!IsSafeName(name) || IsReparsePoint(path))
            {
                continue;
            }

            var info = new FileInfo(path);
            result.Add(new AiMemoryInfo(
                name,
                info.Length,
                string.Equals(name, active, StringComparison.OrdinalIgnoreCase),
                info.LastWriteTimeUtc));
        }

        return Task.FromResult<IReadOnlyList<AiMemoryInfo>>(result);
    }

    public async Task<string?> ReadAsync(string name, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = Resolve(name);
        if (!File.Exists(path))
        {
            return null;
        }

        // 写入侧有限额，但文件可能被外部替换成超大文件：整个读进内存属于不可控分配。
        // 这种情况按「没有这份记忆」处理——记忆是辅助上下文，缺失远好过让整次对话失败。
        if (new FileInfo(path).Length > MaxFileBytes)
        {
            return null;
        }

        return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
    }

    public Task<string?> ReadActiveAsync(CancellationToken cancellationToken) =>
        ReadAsync(ReadActiveName(), cancellationToken);

    public async Task WriteAsync(
        string name,
        string content,
        bool append,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxChars)
        {
            throw new InvalidOperationException($"记忆内容超过 {MaxChars} 字符上限。");
        }

        var path = Resolve(name);
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            var existing = File.Exists(path)
                ? await File.ReadAllTextAsync(path, cancellationToken)
                : string.Empty;
            var updated = append && existing.Length > 0
                ? existing.TrimEnd() + Environment.NewLine + Environment.NewLine + content.Trim()
                : content.Trim();
            if (updated.Length > MaxChars)
            {
                throw new InvalidOperationException(
                    $"写入后记忆将超过 {MaxChars} 字符上限，请先修剪旧内容。");
            }

            if (existing.Length > 0)
            {
                File.Copy(path, path + ".bak", overwrite: true);
            }

            var temporary = path + ".tmp";
            await File.WriteAllTextAsync(temporary, updated, cancellationToken);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task SetActiveAsync(string name, CancellationToken cancellationToken)
    {
        var path = Resolve(name);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("记忆文件不存在。", name);
        }

        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            var temporary = _activePath + ".tmp";
            await File.WriteAllTextAsync(
                temporary,
                JsonSerializer.Serialize(new MemoryState(NormalizeName(name))),
                cancellationToken);
            File.Move(temporary, _activePath, overwrite: true);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        var normalized = NormalizeName(name);
        if (string.Equals(normalized, ReadActiveName(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("不能删除当前活动记忆，请先切换到其他记忆。");
        }

        var path = Resolve(name);
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            var backup = path + ".bak";
            if (File.Exists(backup))
            {
                File.Delete(backup);
            }
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private void EnsureDefault()
    {
        var path = Path.Combine(RootDirectory, DefaultName + ".md");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, string.Empty);
        }
    }

    private string ReadActiveName()
    {
        try
        {
            if (File.Exists(_activePath))
            {
                var state = JsonSerializer.Deserialize<MemoryState>(File.ReadAllText(_activePath));
                if (state is { Name: { Length: > 0 } name } && IsSafeName(name))
                {
                    return NormalizeName(name);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        return DefaultName;
    }

    private string Resolve(string name)
    {
        var normalized = NormalizeName(name);
        var path = Path.GetFullPath(Path.Combine(RootDirectory, normalized + ".md"));
        if (!IsUnderRoot(RootDirectory, path))
        {
            throw new InvalidOperationException("记忆路径越界。");
        }

        if (File.Exists(path) && IsReparsePoint(path))
        {
            throw new InvalidOperationException("记忆文件是符号链接，已拒绝访问。");
        }

        return path;
    }

    private static string NormalizeName(string name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^3];
        }

        if (!IsSafeName(value))
        {
            throw new ArgumentException("记忆名称只能包含字母、数字、点、下划线和短横线。", nameof(name));
        }

        return value.ToLowerInvariant();
    }

    private static bool IsSafeName(string name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name.Length <= 64 &&
        name.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');

    private static bool IsUnderRoot(string root, string path)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    public void Dispose() => _writeGate.Dispose();

    private sealed record MemoryState(string Name);
}