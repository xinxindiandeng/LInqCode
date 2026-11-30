using System.IO;
using System.Windows;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Storage;
using LinqCode.UI.Schema;

namespace LinqCode.UI.Shell;

// 脚本库：打开文档、读文档、样例搜索与读取。全部靠宿主注入的委托拿数据，本身不碰 UI。
/// <summary>只读脚本与示例库；标签页访问回到 UI 线程，示例路径限制在 samples 目录内。</summary>
public sealed class ShellAiScriptLibrary : IAiScriptLibrary
{
    private const int MaxSampleBytes = 256 * 1024;

    internal Func<IReadOnlyList<AiOpenDocument>>? DocumentsProvider { get; set; }

    internal Func<string, string?>? DocumentReader { get; set; }

    internal Func<string>? SamplesDirectoryProvider { get; set; }

    public async Task<IReadOnlyList<AiOpenDocument>> ListOpenDocumentsAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var provider = DocumentsProvider;
        if (provider is null)
        {
            return [];
        }

        var dispatcher = Application.Current?.Dispatcher;
        return dispatcher is not null && !dispatcher.CheckAccess()
            ? await dispatcher.InvokeAsync(provider)
            : provider();
    }

    public async Task<string?> ReadDocumentAsync(
        string documentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reader = DocumentReader;
        if (reader is null)
        {
            return null;
        }

        var dispatcher = Application.Current?.Dispatcher;
        return dispatcher is not null && !dispatcher.CheckAccess()
            ? await dispatcher.InvokeAsync(() => reader(documentId))
            : reader(documentId);
    }

    public Task<IReadOnlyList<AiSampleInfo>> SearchSamplesAsync(
        string query,
        CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<AiSampleInfo>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = SamplesDirectoryProvider?.Invoke();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                return [];
            }

            var results = new List<AiSampleInfo>();
            foreach (var path in EnumerateSampleFiles(root!).Take(2_000))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length > MaxSampleBytes)
                    {
                        continue;
                    }

                    var name = Path.GetFileNameWithoutExtension(path);
                    if (!string.IsNullOrWhiteSpace(query) &&
                        !name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                        !File.ReadAllText(path).Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    results.Add(new AiSampleInfo(
                        Path.GetRelativePath(root, path),
                        path,
                        info.Length));
                    if (results.Count >= 20)
                    {
                        break;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            return results;
        }, cancellationToken);

    public Task<string?> ReadSampleAsync(string name, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = SamplesDirectoryProvider?.Invoke();
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            var path = ResolveSamplePath(root, name);
            if (path is null)
            {
                return null;
            }

            var info = new FileInfo(path);
            if (info.Length > MaxSampleBytes)
            {
                return null;
            }

            return File.ReadAllText(path);
        }, cancellationToken);

    private static IEnumerable<string> EnumerateSampleFiles(string root)
    {
        foreach (var path in Directory.EnumerateFiles(root, "*.linq", SearchOption.AllDirectories)
                     .Concat(Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)))
        {
            var relative = Path.GetRelativePath(root, path);
            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => string.Equals(part, "plugins", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            yield return path;
        }
    }

    private static string? ResolveSamplePath(string root, string name)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(Path.Combine(root, name));
        if (candidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(candidate) &&
            !PathSafety.IsReparsePoint(candidate))
        {
            return candidate;
        }

        var fileName = Path.GetFileName(name);
        foreach (var path in EnumerateSampleFiles(root))
        {
            if (string.Equals(Path.GetFileName(path), fileName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    Path.GetFileNameWithoutExtension(path),
                    fileName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return PathSafety.IsReparsePoint(path) ? null : path;
            }
        }

        return null;
    }

}
