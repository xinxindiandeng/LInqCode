using System.Text;
using System.Text.Json;
using Lp.Abstractions.Execution;
using Lp.Core.Queries;
using Lp.Core.Text;

namespace Lp.Runtime.QueryFiles;

public sealed class QueryFileService : IQueryFileService
{
    private const int RecentLimit = 20;
    private readonly string _recentPath;
    private readonly object _gate = new();

    public QueryFileService(string recentPath) => _recentPath = recentPath;

    public QueryFileContent Open(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var content = TextFile.Read(path);
        var parsed = QueryDocument.Parse(content.Text);
        var document = new QueryDocument(parsed.Header, parsed.Code, parsed.HadHeader, content.Info.NewLine, parsed.IsFileBasedApp);
        return new QueryFileContent(path, document);
    }

    public void Save(string path, QueryDocument document)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(document);

        TextFileInfo info;
        if (File.Exists(path))
        {
            info = TextFile.Read(path).Info;
        }
        else
        {
            info = new TextFileInfo(
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                HasBom: false,
                LineEndings.Detect(document.Code),
                HasMixedLineEndings: false);
        }

        TextFile.Write(path, document.ToFileText(), info);
    }

    public IReadOnlyList<string> LoadRecentFiles()
    {
        lock (_gate)
        {
            if (!File.Exists(_recentPath))
            {
                return Array.Empty<string>();
            }

            try
            {
                var json = File.ReadAllText(_recentPath);
                var items = JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
                return Prune(items);
            }
            catch (JsonException)
            {
                return Array.Empty<string>();
            }
            catch (IOException)
            {
                return Array.Empty<string>();
            }
            catch (UnauthorizedAccessException)
            {
                return Array.Empty<string>();
            }
        }
    }

    private List<string> Prune(List<string> items)
    {
        var pruned = new List<string>(items.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in items)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            // 同一个文件可能以大小写、分隔符不同的写法写进最近列表，先归一化再比较。
            var item = Normalize(raw);
            if (!seen.Add(item) || !File.Exists(item))
            {
                continue;
            }

            pruned.Add(item);
            if (pruned.Count >= RecentLimit)
            {
                break;
            }
        }

        if (pruned.Count != items.Count)
        {
            Persist(pruned);
        }

        return pruned;
    }

    private void Persist(List<string> items)
    {
        try
        {
            var directory = Path.GetDirectoryName(_recentPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tmp = _recentPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(items));
            File.Move(tmp, _recentPath, overwrite: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void AddRecentFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        lock (_gate)
        {
            var normalized = Normalize(path);
            var list = LoadRecentFiles().ToList();
            list.RemoveAll(item => string.Equals(
                Normalize(item),
                normalized,
                StringComparison.OrdinalIgnoreCase));
            list.Insert(0, normalized);
            if (list.Count > RecentLimit)
            {
                list.RemoveRange(RecentLimit, list.Count - RecentLimit);
            }

            Persist(list);
        }
    }

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}
