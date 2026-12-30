using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Results;

// 增量追加：页面已渲染前 N 块时只把新增块插进 DOM，避免整页重建/写盘/重新导航。
public partial class ResultsView
{
    /// <summary>
    /// 页面上的前 N 块与本次完全一致时，只把新增的块追加进 DOM。
    /// </summary>
    /// <remarks>
    /// 比较必须按<b>引用</b>：<see cref="ResultChunk"/> 是 record，值相等会把整串 HTML 哈希一遍。
    /// 新块带 <see cref="ResultChunk.Slot"/> 表示要替换页面上的占位块，追加做不到，只能整页重建。
    /// </remarks>
    internal static bool CanAppend(
        IReadOnlyList<ResultChunk> rendered,
        IReadOnlyList<ResultChunk> current,
        bool documentMode,
        bool themeMatches,
        bool nestingMatches,
        out int appended)
    {
        appended = 0;
        if (!documentMode || !themeMatches || !nestingMatches)
        {
            return false;
        }

        // 空页面（占位符「正在运行/暂无结果」）没有可追加的底稿，首块也得整页渲染一次。
        if (rendered.Count == 0 || current.Count <= rendered.Count)
        {
            return false;
        }

        for (var i = 0; i < rendered.Count; i++)
        {
            if (!ReferenceEquals(rendered[i], current[i]))
            {
                return false;
            }
        }

        for (var i = rendered.Count; i < current.Count; i++)
        {
            if (!string.IsNullOrEmpty(current[i].Slot))
            {
                return false;
            }
        }

        appended = current.Count - rendered.Count;
        return true;
    }

    /// <summary>把新增块拼成一段 HTML（与整页重建共用 <see cref="AppendChunkHtml"/>）。</summary>
    private string BuildAppendedHtml(IReadOnlyList<ResultChunk> chunks, int start)
    {
        EnsureNestingCache(chunks);

        var builder = new StringBuilder(1024);
        for (var i = start; i < chunks.Count; i++)
        {
            AppendChunkHtml(builder, chunks[i], i, _chartStates, ThemeManager.IsDark, NestingLevel, _nestingCache);
        }

        return builder.ToString();
    }

    /// <summary>把新增块插入当前页面，不重新导航（滚动位置、已展开的图表都保留）。</summary>
    private async Task AppendChunksAsync(IReadOnlyList<ResultChunk> chunks)
    {
        _appendBusy = true;
        var failed = false;
        var start = _renderedChunks.Count;
        var snapshot = chunks.ToArray();
        try
        {
            var core = Core;
            if (core is null)
            {
                failed = true;
                return;
            }

            var html = BuildAppendedHtml(snapshot, start);
            var result = await core.ExecuteScriptAsync(
                $"window.lpAppendResults && window.lpAppendResults({JsonSerializer.Serialize(html)});").ConfigureAwait(true);

            // 返回 false/null：页面已换掉（导航中）或没有结果容器，追加没落地。
            if (result is "false" or "null")
            {
                failed = true;
                return;
            }

            // 新控件需要补一次 ready 公告（整页版只在 DOMContentLoaded 时发一次）。
            await core.ExecuteScriptAsync("window.lpAnnounceControls && window.lpAnnounceControls();").ConfigureAwait(true);

            _renderedChunks = snapshot;
            _lastHtmlBytes += Encoding.UTF8.GetByteCount(html);
            if (AutoScrollToEnd)
            {
                await core.ExecuteScriptAsync(ResultScroll.ScrollToEndScript).ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            // 追加失败不是致命的：退回整页重建一定能画出正确结果。
            Debug.WriteLine($"结果增量追加失败：{ex}");
            failed = true;
        }
        finally
        {
            _appendBusy = false;
            if (failed)
            {
                _renderedDocument = false;
                _renderedChunks = Array.Empty<ResultChunk>();
            }

            if (_appendPending || failed)
            {
                _appendPending = false;
                Rebuild();
            }
        }
    }
}
