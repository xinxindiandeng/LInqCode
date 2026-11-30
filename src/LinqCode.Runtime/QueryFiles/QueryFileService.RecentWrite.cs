using System.Text.Json;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.QueryFiles;

/// <summary>「最近文件」列表的<b>写路径</b>：加条目、并发核对、落盘。</summary>
/// <remarks>
/// 与读路径分文件的理由：读路径的难点是「缓存什么时候失效」，写路径的难点是
/// 「谁有资格覆盖谁」。两者放在一起时，任何一个问题都得在一大段代码里翻。
/// 读路径见 <c>QueryFileService.Recent.cs</c>。
/// </remarks>
public sealed partial class QueryFileService
{
    /// <summary>
    /// 串行化「读—算—写」这一整段的锁。
    /// </summary>
    /// <remarks>
    /// 只有写者（<see cref="AddRecentFile"/>）和「剪枝需要落盘」的核对段（<see cref="CompactRecent"/>）
    /// 会拿它。读路径刻意不拿锁：它拿不出与写者共享的任何状态，
    /// 拿锁只会让「菜单重建」和「保存文件」互相等待。
    /// </remarks>
    private readonly object _gate = new();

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

    private void Persist(List<string> items)
    {
        try
        {
            // 目录自建、唯一临时名与重试都在 AtomicFile 里。
            // 原先用固定 ".tmp" 名：同进程并发 Persist 会互相覆盖，替换被拒时也没有重试。
            AtomicFile.WriteAllText(_recentPath, JsonSerializer.Serialize(items));

            // 盘上内容已变，缓存里的 Raw / 归一化结果全部作废。
            // 写失败时不动缓存：盘没变，旧缓存仍然是对的。
            Volatile.Write(ref _cache, null);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
