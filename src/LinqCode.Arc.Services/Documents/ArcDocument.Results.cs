using System.Text.Json;
using System.Threading.Channels;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Services.Debugging;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Results;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;

namespace LinqCode.Arc.Services.Documents;

public partial class ArcDocument
{
    // 可变槽位（DumpContainer）当前的落点。只在界面线程读写（都在 ApplyChunk 里）。
    // 值存「上一次这个槽产出的那几条结果」的引用，靠引用反查位置 —— 存绝对索引的话，
    // 中间任何一次插入/删除都要把所有槽的索引平移一遍，漏一个就是错位。
    private readonly Dictionary<string, List<DocumentResult>> _slotItems = new(StringComparer.Ordinal);

    // 同上，但记的是导出用 HTML 在 RawHtml 里的下标（导出不经过结果对象）。
    private readonly Dictionary<string, int> _slotHtmlIndex = new(StringComparer.Ordinal);

    /// <summary>
    /// 结果块到达（任意线程）。解析放后台线程，成品按到达顺序回界面线程应用。
    /// </summary>
    /// <remarks>
    /// HTML 块是 <c>XDocument</c> 全量解析、Grid 块是全表布局（列宽计算 + 行物化），
    /// 大块会把界面线程占住——违反语法树页已遵守的「后台算 + 回界面线程 Apply」约定。
    /// </remarks>
    internal void Accept(ResultChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (chunk.Kind == ResultPayloadKind.Sql)
        {
            // SQL 块不是「结果」：它只喂给 SQL 页签，不能混进结果列表。
            var sql = chunk.Text;
            _post(() => SetExecutedSql(sql));
            return;
        }

        lock (_chunkGate)
        {
            // 留一份原块：折叠层级一变，结果区要按原块重解析（解析后的块已经把嵌套压平了）。
            // 可变槽位（DumpContainer）在同一位置覆盖：留着旧块会让「换折叠层级」把过期内容
            // 重新解析回结果区，看起来像是面板自己退回去了。
            if (chunk.Slot is { Length: > 0 } slot)
            {
                var slotIndex = _resultChunks.FindIndex(existing =>
                    string.Equals(existing.Slot, slot, StringComparison.Ordinal));
                if (slotIndex >= 0)
                {
                    _resultChunks[slotIndex] = chunk;
                }
                else
                {
                    _resultChunks.Add(chunk);
                }
            }
            else
            {
                _resultChunks.Add(chunk);
            }

            // 上一轮已被 Drain 收尾（channel 完成、泵退出）：为晚到的块重开一轮，避免静默丢弃。
            if (_chunkPump is null || _chunkPump.IsCompleted)
            {
                StartRound();
            }

            if (!_chunkChannel.Writer.TryWrite(chunk))
            {
                // 极小窗口：TryComplete 刚生效但泵尚未完成。重开一轮再接。
                StartRound();
                _chunkChannel.Writer.TryWrite(chunk);
            }
        }
    }

    /// <summary>开一轮新的「通道 + 单消费者」。调用方必须持有 <see cref="_chunkGate"/>。</summary>
    private void StartRound()
    {
        var channel = CreateChunkChannel();
        _chunkChannel = channel;
        // 把 reader 作为参数捕获，而不是在泵里读字段：换轮发生在锁内，
        // 泵若在运行前才去读字段，可能拿到下一轮的通道，变成两个泵抢同一个 reader。
        _chunkPump = Task.Run(() => PumpChunksAsync(channel.Reader));
    }

    /// <summary>结果泵：后台逐块解析并按序回界面线程应用，直到通道被 Drain 收尾。</summary>
    private async Task PumpChunksAsync(ChannelReader<ResultChunk> reader)
    {
        await foreach (var next in reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                IReadOnlyList<DocumentResult> items;
                try
                {
                    items = ToItems(next, _resultsNestingLevel);
                }
                catch (Exception ex)
                {
                    // 解析失败降级成文本块：一个畸形 Dump 不能让结果泵停摆（否则后续块永远不上屏）。
                    items = [new TextResult(TitleOf(next), Loc("Results.ParseFailed", "结果解析失败") + "：" + ex.Message)];
                }

                await PostToUiAsync(() => ApplyChunk(next, items)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // 界面侧应用失败（文档已关闭等）：丢弃本块，泵继续吃后面的。
                System.Diagnostics.Debug.WriteLine($"结果块应用失败：{ex}");
            }
        }
    }

    /// <summary>
    /// 等待结果泵把已入队的块全部处理完。<see cref="RunAsync"/> 返回前必须排空——
    /// 它的契约是「结果全部写回后完成」，这也是离屏验收与单测的确定性时序点。
    /// </summary>
    internal async Task DrainPendingChunksAsync()
    {
        while (true)
        {
            Task pump;
            lock (_chunkGate)
            {
                // 完成写入侧：ReadAllAsync 会把剩余项读完再结束，不需要额外屏障。
                _chunkChannel.Writer.TryComplete();
                pump = _chunkPump ?? Task.CompletedTask;
            }

            await pump.ConfigureAwait(true);

            lock (_chunkGate)
            {
                // 等的是同一轮：没有晚到块重开新一轮，排空即完成。
                if (ReferenceEquals(pump, _chunkPump ?? Task.CompletedTask))
                {
                    return;
                }
            }
        }
    }

    private void ApplyChunk(ResultChunk chunk, IReadOnlyList<DocumentResult> items)
    {
        if (chunk.Kind == ResultPayloadKind.Html && chunk.Html is { } html)
        {
            if (chunk.Slot is { Length: > 0 } htmlSlot && _slotHtmlIndex.TryGetValue(htmlSlot, out var htmlIndex))
            {
                // 导出用的 HTML 也要跟着换，否则「保存为 HTML」里还是第一次的内容。
                _rawHtmlChars += html.Length - RawHtml[htmlIndex].Length;
                RawHtml[htmlIndex] = html;
            }
            else
            {
                if (chunk.Slot is { Length: > 0 } newSlot)
                {
                    _slotHtmlIndex[newSlot] = RawHtml.Count;
                }

                RawHtml.Add(html);
                _rawHtmlChars += html.Length;
            }

            TrimRawHtml();
        }

        if (chunk.Slot is { Length: > 0 } slot)
        {
            ReplaceSlot(slot, items);
            return;
        }

        foreach (var item in items)
        {
            Add(item);
        }
    }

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

    /// <summary>把动作排进界面队列并等待其执行完。泵据此保证「解析 N+1」不会先于「应用 N」上屏。</summary>
    private Task PostToUiAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _post(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task;
    }

    /// <summary>会话状态变化（任意线程）。</summary>
    internal void AcceptStatus(QueryStatusInfo status)
    {
        ArgumentNullException.ThrowIfNull(status);
        _post(() =>
        {
            StatusText = status.Status switch
            {
                QueryStatus.Running => Loc("Run.Running", "运行中…"),
                QueryStatus.Completed => Loc("Run.Completed", "完成"),
                QueryStatus.Cancelled => Loc("Run.Cancelled", "已取消"),
                QueryStatus.Failed => Loc("Run.Failed", "运行失败"),
                _ => StatusText,
            };
        });
    }

}
