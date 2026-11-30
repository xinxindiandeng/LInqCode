using System.Text.Json;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.QueryFiles;

/// <summary>「最近文件」列表的<b>读路径</b>：读盘缓存 + 剪枝。</summary>
/// <remarks>
/// 这里的每一次改动都在回答同一个问题：<b>哪个结论可以缓存，哪个不能</b>。
/// 结论：能缓存的是「读文件 + 反序列化 + 归一化」——它们与盘上内容一一对应；
/// 不能缓存的是「这些文件此刻还在不在」——recent.json 一个字节都不会变，
/// 而文件系统随时在变。写路径（含并发核对与落盘）见 <c>QueryFileService.RecentWrite.cs</c>。
/// </remarks>
public sealed partial class QueryFileService
{    /// <summary>
    /// 读盘结果的缓存：不可变对象整体替换，读侧用 <see cref="Volatile"/> 无锁取引用。
    /// </summary>
    /// <remarks>
    /// 只缓存「读文件 + 反序列化 + 归一化」这段与盘上内容一一对应的计算，
    /// <b>不缓存剪枝结果</b>。剪枝要回答的是「这些文件此刻还在不在」，
    /// 它的答案会随外部删除而变，而 recent.json 一个字节都不会变 ——
    /// 一旦把剪枝结果也缓存起来，用户删掉的文件就会一直挂在菜单上直到下次写盘。
    /// 这是本缓存能叫「语义无损」的唯一原因：省的是解析，不是判定。
    /// </remarks>
    private RecentCache? _cache;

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
    private RecentSnapshot? ReadAndPrune()
    {
        var stat = StatRecent();
        if (!stat.Exists)
        {
            // 文件没建过时 AtomicFile.ReadAllText 抛的 IOException（FileNotFoundException /
            // DirectoryNotFoundException）本来就走「返回 null」，这里提前判掉等于少一次
            // 抛异常，语义不变。
            return null;
        }

        RecentCache source;
        var cache = Volatile.Read(ref _cache);
        if (cache is not null && cache.Matches(stat))
        {
            source = cache;
        }
        else if (ReadUncached() is { } loaded)
        {
            source = loaded;
        }
        else
        {
            return null;
        }

        var pruned = Prune(source.Normalized);
        return new RecentSnapshot(pruned, pruned.Count != source.OriginalCount, source.Raw);
    }

    /// <summary>真正读盘并归一化；同时负责把结果放进缓存。</summary>
    /// <remarks>
    /// 读之前和读之后各 stat 一次，只有两次一致才写缓存。原因是时序：
    /// 若在「读完文件」到「取时间戳」之间有人替换了文件，把替换后的戳配到替换前的内容上，
    /// 下次调用就会以为缓存命中而返回过期列表 —— 这个错误不报错、不崩溃，
    /// 只表现为「最近文件里有一条已经删掉/改名的路径」，属于最难查的那一类。
    /// 两次不一致就干脆不缓存，退化成「这次多读一遍」，正确性优先。
    /// </remarks>
    private RecentCache? ReadUncached()
    {
        var before = StatRecent();

        string raw;
        List<string> parsed;
        try
        {
            raw = AtomicFile.ReadAllText(_recentPath);
            parsed = JsonSerializer.Deserialize<List<string>>(raw) ?? new List<string>();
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

        var after = StatRecent();
        var normalized = NormalizeAll(parsed);
        var cache = new RecentCache(raw, normalized, parsed.Count, after.Stamp, after.Length);
        if (before.Exists == after.Exists && before.Stamp == after.Stamp && before.Length == after.Length)
        {
            Volatile.Write(ref _cache, cache);
        }

        return cache;
    }

    /// <summary>归一化、去重（不看文件是否还在），保留原始顺序。</summary>
    /// <remarks>
    /// 与 <see cref="Prune"/> 的分工：这里排除的是「同一路径的不同写法」这种纯字符串问题，
    /// 它的结论只取决于 recent.json 的内容，所以可以跟着缓存一起复用；
    /// 而「文件还在不在」取决于文件系统，必须每次重算。
    /// <para>
    /// 这里刻意不按上限截断：截断要放在探活之后。否则前几条被删掉时，列表会永远空着
    /// 最后几个位置 —— 后面那些本来还能补上来的条目已经被归一化阶段丢掉了。
    /// </para>
    /// </remarks>
    private List<string> NormalizeAll(List<string> items)
    {
        var normalized = new List<string>(items.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in items)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            // 同一个文件可能以大小写、分隔符不同的写法写进最近列表，先归一化再比较。
            var item = Normalize(raw);
            if (seen.Add(item))
            {
                normalized.Add(item);
            }
        }

        return normalized;
    }

    /// <summary>剔除已删除的文件，并按上限截断。</summary>
    /// <remarks>
    /// 只算不写：写回要由调用方在锁内、基于「盘上内容未变」的核对来做。
    /// 早先这里直接 <see cref="Persist"/>，等于在锁外写盘，并发下会覆盖别人的新内容。
    /// </remarks>
    private List<string> Prune(IReadOnlyList<string> normalized)
    {
        var pruned = new List<string>(normalized.Count);
        foreach (var item in normalized)
        {
            if (!File.Exists(item))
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

    /// <summary>把路径规范成绝对路径；非法路径原样返回（探活时会判 false）。</summary>
    /// <remarks>读路径的归一化与写路径的去重都用它，所以留在两处共用的主文件里。</remarks>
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

    /// <summary>recent.json 的一次 stat 结果。</summary>
    private readonly record struct RecentStat(bool Exists, DateTime Stamp, long Length);

    private RecentStat StatRecent()
    {
        try
        {
            var info = new FileInfo(_recentPath);
            // Exists 为 false 时不要碰 Length：FileInfo.Length 在文件不存在时抛异常，
            // 而 LastWriteTimeUtc 只是返回 1601 年，两者行为不一致，很容易写成「有时抛有时不抛」。
            return info.Exists
                ? new RecentStat(true, info.LastWriteTimeUtc, info.Length)
                : default;
        }
        catch (IOException)
        {
            return default;
        }
        catch (UnauthorizedAccessException)
        {
            return default;
        }
    }

    /// <summary>
    /// 一次读盘的结果，作为不可变快照整体发布。
    /// </summary>
    /// <param name="Raw">读到的原文，写回前用它判断盘上内容有没有被别人改过。</param>
    /// <param name="Normalized">已归一化去重、但**未探活**的列表。</param>
    /// <param name="OriginalCount">反序列化后的原始条数，用来判断剪枝是否丢掉过条目。</param>
    /// <param name="Stamp">写缓存那一刻的修改时间。</param>
    /// <param name="Length">写缓存那一刻的文件长度。</param>
    private sealed record RecentCache(
        string Raw,
        IReadOnlyList<string> Normalized,
        int OriginalCount,
        DateTime Stamp,
        long Length)
    {
        /// <summary>盘上文件是否仍是这份缓存对应的那个版本。</summary>
        /// <remarks>
        /// 用「修改时间 + 长度」而不是内容哈希：哈希要读整份文件，那正是要省掉的开销。
        /// 反过来的失效面是「同一时间戳、同一长度的替换」—— 本仓库所有写入都走
        /// <see cref="AtomicFile"/>（临时文件 + 原子替换），两次写入必然跨越至少一次
        /// 真实的文件 I/O，撞同一时间戳的概率可以忽略；即便撞上，后果也只是菜单里
        /// 多显示一条旧路径，下一次写盘就恢复。
        /// </remarks>
        public bool Matches(RecentStat stat) =>
            stat.Exists && stat.Stamp == Stamp && stat.Length == Length;
    }

    /// <summary>一次「读盘 + 剪枝」的结果。</summary>
    /// <param name="Items">剪枝后要展示的列表。</param>
    /// <param name="DroppedAny">剪枝是否丢掉过条目——丢掉过才需要落盘。</param>
    /// <param name="Raw">读到的原文，写回前用它判断盘上内容有没有被别人改过。</param>
    private readonly record struct RecentSnapshot(List<string> Items, bool DroppedAny, string Raw);
}
