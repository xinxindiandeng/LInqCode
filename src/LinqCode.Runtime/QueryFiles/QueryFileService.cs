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
        // 读盘与剪枝（含 N 次 File.Exists）全部在锁外。
        // 这个方法在「最近文件」菜单每次重建时都会被调（ArcDocumentHost.RecentFiles 是属性，
        // get 一次就重读一遍），原来整段持锁，于是列表越长菜单越慢，同时打开的
        // AddRecentFile 也被一起挡在外面 —— 而这两件事本来没有互相依赖。
        var snapshot = ReadAndPrune();
        if (snapshot is not { } value)
        {
            return Array.Empty<string>();
        }

        if (value.DroppedAny)
        {
            // 剪枝结果得落盘才算真清掉，否则下次读还得再剪一遍。
            // 但写回不能直接用这里算出的快照，必须先进锁核对盘上内容 —— 见 CompactRecent。
            CompactRecent(value.Raw, value.Items);
        }

        return value.Items;
    }

    /// <summary>锁外读盘并剪枝；文件不存在、读不出或 JSON 损坏时返回 <see langword="null"/>。</summary>
    /// <remarks>
    /// 不再先 <c>File.Exists</c> 再读：文件没建过时 <see cref="AtomicFile.ReadAllText"/> 抛的
    /// <see cref="IOException"/>（<c>FileNotFoundException</c> / <c>DirectoryNotFoundException</c>）
    /// 已经被下面捕获，语义一样但少一次 stat。
    /// </remarks>
    private RecentSnapshot? ReadAndPrune()
    {
        string raw;
        List<string> items;
        try
        {
            raw = AtomicFile.ReadAllText(_recentPath);
            items = JsonSerializer.Deserialize<List<string>>(raw) ?? new List<string>();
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

        var pruned = Prune(items);
        return new RecentSnapshot(pruned, pruned.Count != items.Count, raw);
    }

    /// <summary>把剪枝结果落盘：锁内重读，确认盘上内容仍是当初读到的那份，才写。</summary>
    /// <remarks>
    /// 从读快照到这里之间可能已经有人 <see cref="AddRecentFile"/> 过。这时直接写剪枝结果
    /// 就是「旧快照后落盘」，会把刚插进去的条目抹掉 —— 锁内写盘那批代码防的正是这件事。
    /// 所以锁内只比一次原文：一样，说明剪枝结论对当前内容仍成立，写；不一样，就让新内容
    /// 在它自己那次读或下次 <c>Add</c> 时再剪，宁可晚一轮落盘，也不拿过期结论覆盖。
    /// 代价是锁内仍有「一次读 + 一次写」，但没有了 N 次 stat，且只在真的要剪枝时才走到。
    /// </remarks>
    private void CompactRecent(string expectedRaw, List<string> pruned)
    {
        lock (_gate)
        {
            string current;
            try
            {
                current = AtomicFile.ReadAllText(_recentPath);
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }

            if (!string.Equals(current, expectedRaw, StringComparison.Ordinal))
            {
                return;
            }

            Persist(pruned);
        }
    }

    /// <summary>归一化、去重、剔除已删除的文件，并按上限截断。</summary>
    /// <remarks>
    /// 只算不写：写回要由调用方在锁内、基于「盘上内容未变」的核对来做。
    /// 早先这里直接 <see cref="Persist"/>，等于在锁外写盘，并发下会覆盖别人的新内容。
    /// </remarks>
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
            // 锁内读 + 剪枝但不写回：下面这次 Persist 会整体覆盖，多写一遍纯属浪费；
            // 而且剪枝必须基于盘上最新内容，否则会把已删除的文件写回列表。
            var list = ReadAndPrune()?.Items ?? new List<string>();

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

    /// <summary>一次「读盘 + 剪枝」的结果。</summary>
    /// <param name="Items">剪枝后要展示的列表。</param>
    /// <param name="DroppedAny">剪枝是否丢掉过条目——丢掉过才需要落盘。</param>
    /// <param name="Raw">读到的原文，写回前用它判断盘上内容有没有被别人改过。</param>
    private readonly record struct RecentSnapshot(List<string> Items, bool DroppedAny, string Raw);
}
