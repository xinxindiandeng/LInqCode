using LinqCode.Arc.Services.Results;

namespace LinqCode.Arc.Services.Documents;

// 可变槽位（DumpContainer）与原始 HTML 副本的维护：替换/裁剪/定位下标。
public partial class ArcDocument
{
    // 可变槽位（DumpContainer）当前的落点。只在界面线程读写（都在 ApplyChunk 里）。
    // 值存「上一次这个槽产出的那几条结果」的引用，靠引用反查位置 —— 存绝对索引的话，
    // 中间任何一次插入/删除都要把所有槽的索引平移一遍，漏一个就是错位。
    private readonly Dictionary<string, List<DocumentResult>> _slotItems = new(StringComparer.Ordinal);

    // 同上，但记的是导出用 HTML 在 RawHtml 里的下标（导出不经过结果对象）。
    private readonly Dictionary<string, int> _slotHtmlIndex = new(StringComparer.Ordinal);

    /// <summary>原始 HTML 副本超限时丢最旧的：槽位下标跟着整体前移，被裁掉的槽位不再参与替换。</summary>
    private void TrimRawHtml()
    {
        while (RawHtml.Count > MaxRawHtmlChunks
            || (_rawHtmlChars > MaxRawHtmlChars && RawHtml.Count > 1))
        {
            _rawHtmlChars -= RawHtml[0].Length;
            RawHtml.RemoveAt(0);
            foreach (var slot in _slotHtmlIndex.Keys.ToArray())
            {
                var index = _slotHtmlIndex[slot];
                if (index <= 0)
                {
                    _slotHtmlIndex.Remove(slot);
                }
                else
                {
                    _slotHtmlIndex[slot] = index - 1;
                }
            }
        }
    }

    /// <summary>槽位块刷新：就地替换上一次那几条结果，保持它在结果区里的位置。</summary>
    private void ReplaceSlot(string slot, IReadOnlyList<DocumentResult> items)
    {
        if (!_slotItems.TryGetValue(slot, out var previous) || IndexOfItem(previous) is not { } start)
        {
            _slotItems[slot] = [.. items];
            foreach (var item in items)
            {
                Add(item);
            }

            return;
        }

        // 先覆盖公共长度，再处理长短差：DumpContainer 的内容通常长度不变（改个数字），
        // 这条路径只发 N 次 Replace，不触碰后面的块。
        var common = Math.Min(previous.Count, items.Count);
        for (var i = 0; i < common; i++)
        {
            Results[start + i] = items[i];
        }

        for (var i = previous.Count - 1; i >= items.Count; i--)
        {
            Results.RemoveAt(start + i);
        }

        for (var i = previous.Count; i < items.Count; i++)
        {
            Results.Insert(start + i, items[i]);
        }

        _slotItems[slot] = [.. items];
        RaisePropertyChanged(nameof(HasResults));
        RaisePropertyChanged(nameof(ResultCountText));
        RaiseStalenessChanged();
        ForEachOutput(o => o.OnResultsChanged());
    }

    /// <summary>按引用找上一次那条结果现在的位置；找不到说明已被清空或折叠重排，按新块处理。</summary>
    private int? IndexOfItem(List<DocumentResult> previous)
    {
        if (previous.Count == 0)
        {
            return null;
        }

        var first = previous[0];
        for (var i = 0; i < Results.Count; i++)
        {
            if (ReferenceEquals(Results[i], first))
            {
                return i;
            }
        }

        return null;
    }
}
