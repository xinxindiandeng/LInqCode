using System.Text;
using System.Text.Json;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Queries;
using LinqCode.Core.Text;

namespace LinqCode.Runtime.QueryFiles;

public sealed class QueryFileService : IQueryFileService
{
    private readonly string _recentPath;
    private readonly int _recentLimit;
    private readonly object _gate = new();

    /// <summary>最近文件列表上限在启动时注入（设置项 files.recentLimit），运行期不改。</summary>
    public QueryFileService(string recentPath, int recentLimit = 20)
    {
        _recentPath = recentPath;
        _recentLimit = Math.Max(1, recentLimit);
    }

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
                var json = AtomicFile.ReadAllText(_recentPath);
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
            if (pruned.Count >= _recentLimit)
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
            // 目录自建、唯一临时名与重试都在 AtomicFile 里。
            // 原先用固定 ".tmp" 名：同进程并发 Persist 会互相覆盖，替换被拒时也没有重试。
            AtomicFile.WriteAllText(_recentPath, JsonSerializer.Serialize(items));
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

            // 同一个文件可能以大小写不同的写法进来（粘贴路径、跨平台同步的配置）。
            // 在区分大小写的文件系统上，「不存在的那种写法」会把真实条目顶掉，
            // 之后 Prune 又因为 File.Exists 为 false 把它丢掉——整个条目就消失了
            // （CI 的 linux-x64 上表现为 LoadRecentFiles 返回空集合）。
            // 所以要插入的路径不在盘上、而列表里已有等价且在盘的那条时，沿用已有的写法。
            if (!File.Exists(normalized))
            {
                var existing = list.FirstOrDefault(item =>
                    File.Exists(item) &&
                    string.Equals(Normalize(item), normalized, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    normalized = existing;
                }
            }

            list.RemoveAll(item => string.Equals(
                Normalize(item),
                normalized,
                StringComparison.OrdinalIgnoreCase));
            list.Insert(0, normalized);
            if (list.Count > _recentLimit)
            {
                list.RemoveRange(_recentLimit, list.Count - _recentLimit);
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
