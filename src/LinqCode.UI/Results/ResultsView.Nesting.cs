using System.Diagnostics;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.UI.Results;

// 折叠缓存：嵌套层级变化的异步重算与流式新块的增量补齐。
public partial class ResultsView
{
    /// <summary>
    /// 层级变了：后台把每一块折好存表，然后重排结果区。
    /// </summary>
    /// <remarks>
    /// 期间用户又点了一次时以最新一次为准（旧结果直接丢掉）——与 Arc 端
    /// <c>ArcDocument.SetResultsNestingLevelAsync</c> 同一套语义。
    /// </remarks>
    private async void ApplyNestingLevelAsync()
    {
        try
        {
            var level = NestingLevel;
            var chunks = CurrentChunks();

            if (level == ResultNesting.ShowAll)
            {
                _nestingCache.Clear();
                _nestingCacheLevel = level;
                Rebuild();
                return;
            }

            var folded = await Task.Run(() =>
            {
                var map = new Dictionary<ResultChunk, string>(ReferenceEqualityComparer.Instance);
                foreach (var chunk in chunks)
                {
                    if (chunk.Kind == ResultPayloadKind.Html && !string.IsNullOrEmpty(chunk.Html))
                    {
                        map[chunk] = ResultNesting.Apply(chunk.Html, level);
                    }
                }

                return map;
            }).ConfigureAwait(true);

            if (level != NestingLevel || !IsLoaded)
            {
                // 又改了一次层级（或视图已经卸载）：这次的结果过期，留给最新那次收尾。
                return;
            }

            _nestingCache.Clear();
            foreach (var pair in folded)
            {
                _nestingCache[pair.Key] = pair.Value;
            }

            _nestingCacheLevel = level;
            Rebuild();
        }
        catch (Exception ex)
        {
            // 折叠失败不能让结果区变空白：退回「按原样显示」，并把原因留在调试输出里。
            Debug.WriteLine($"折叠结果嵌套层级失败：{ex}");
            _nestingCache.Clear();
            _nestingCacheLevel = NestingLevel;
            Rebuild();
        }
    }

    /// <summary>
    /// 保证「当前这批块」在缓存里都有折叠结果，并淘汰换了文档后残留的旧块。
    /// </summary>
    private void EnsureNestingCache(IReadOnlyList<ResultChunk> chunks)
    {
        var level = NestingLevel;
        if (_nestingCacheLevel != level)
        {
            // 没走后台那条路（例如层级在加载前就设好了）：就地补，下一轮重建就命中了。
            _nestingCache.Clear();
            _nestingCacheLevel = level;
        }

        if (level == ResultNesting.ShowAll)
        {
            if (_nestingCache.Count > 0)
            {
                _nestingCache.Clear();
            }

            return;
        }

        var live = new HashSet<ResultChunk>(ReferenceEqualityComparer.Instance);
        foreach (var chunk in chunks)
        {
            if (chunk.Kind != ResultPayloadKind.Html || string.IsNullOrEmpty(chunk.Html))
            {
                continue;
            }

            live.Add(chunk);
            if (!_nestingCache.ContainsKey(chunk))
            {
                // 流式到货的新块：只折这一块（不是整批重折）。
                _nestingCache[chunk] = ResultNesting.Apply(chunk.Html, level);
            }
        }

        if (_nestingCache.Count != live.Count)
        {
            foreach (var stale in _nestingCache.Keys.Where(key => !live.Contains(key)).ToArray())
            {
                _nestingCache.Remove(stale);
            }
        }
    }
}
