using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.UI.Debugging;
using LinqCode.UI.Localization;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Web.WebView2.Core;
using System.Text.Json;

namespace LinqCode.UI.Results;

public partial class ResultsView
{
    private static void OnChunksChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (ResultsView)d;
        if (e.OldValue is INotifyCollectionChanged oldCollection)
        {
            oldCollection.CollectionChanged -= view.OnCollectionChanged;
        }

        if (e.NewValue is INotifyCollectionChanged newCollection)
        {
            newCollection.CollectionChanged += view.OnCollectionChanged;
        }

        // 换了一批结果（换标签/重跑）：折叠缓存按块引用索引，旧块的结果在这里必须一起扔掉。
        view._nestingCache.Clear();

        // 页面底稿也作废：新一批块与上一次渲染的内容没有可比性，只能整页重来。
        view._renderedChunks = Array.Empty<ResultChunk>();
        view._renderedDocument = false;

        view.Rebuild();
    }

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (ResultsView)d;
        if (e.Property == NestingLevelProperty)
        {
            // 折叠要解析整块 XML：大结果上在界面线程做会明显卡一下，丢到后台折完再重排。
            view.ApplyNestingLevelAsync();
            return;
        }

        view.Rebuild();
    }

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

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleRebuild();

    private void ScheduleRebuild()
    {
        if (_renderPending)
        {
            return;
        }

        _renderPending = true;
        _renderTimer.Start();
    }

    private void OnRenderTimerTick(object? sender, EventArgs e)
    {
        _renderTimer.Stop();
        _renderTimer.Interval = TimeSpan.FromMilliseconds(60);
        _renderPending = false;
        if (IsLoaded)
        {
            Rebuild();
        }
    }

    private void ScheduleRebuildAfter(TimeSpan delay)
    {
        if (_renderPending)
        {
            return;
        }

        _renderPending = true;
        _renderTimer.Interval = delay < TimeSpan.FromMilliseconds(60) ? TimeSpan.FromMilliseconds(60) : delay;
        _renderTimer.Start();
    }

    private void Rebuild()
    {
        // 追加脚本还没跑完：等它收尾时会再排一次，两次追加交叉写 DOM 会丢块。
        if (_appendBusy)
        {
            _appendPending = true;
            return;
        }

        var chunks = CurrentChunks();

        // 结果页真正有输出时才初始化 WebView2；空启动不再付这份开销。
        if (IsLoaded && _activeTab == "results" && !_webViewReady && (chunks.Count > 0 || IsRunning))
        {
            _ = EnsureWebViewAsync();
        }

        StatusText.Text = IsRunning
            ? LocalizationHub.Current?["Results.Running"] ?? "Running..."
            : string.Empty;
        RunningBadge.Visibility = string.IsNullOrEmpty(StatusText.Text)
            ? Visibility.Collapsed
            : Visibility.Visible;

        var gridCount = 0;
        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            if (chunk.Kind == ResultPayloadKind.Grid && chunk.Grid is not null)
            {
                gridCount++;
            }
        }

        var showGrid = gridCount > 0 && gridCount == chunks.Count;

        GridHost.Visibility = showGrid ? Visibility.Visible : Visibility.Collapsed;
        WebView.Visibility = showGrid || !_webViewReady ? Visibility.Collapsed : Visibility.Visible;
        FallbackBox.Visibility = showGrid || _webViewReady ? Visibility.Collapsed : Visibility.Visible;

        EmptyText.Visibility = chunks.Count == 0 && !IsRunning && !_webViewReady && !showGrid
            ? Visibility.Visible
            : Visibility.Collapsed;

        FallbackBox.Text = _webViewReady ? string.Empty : BuildFallbackText(chunks);

        if (showGrid)
        {
            UpdateResultSets(chunks);
            return;
        }

        GridResults.Source = null;
        if (!_webViewReady || _activeTab != "results" || _collapsed)
        {
            // 不可见时不导航；切回结果页或展开时会再 Rebuild 一次。
            return;
        }

        // 页面上已经是同一批块：不必再导航一次（运行状态徽标已在上面更新）。
        if (SamePage(chunks))
        {
            return;
        }

        // 首屏之后只追加新增块：整页重建、写盘、重新导航的代价随块数二次增长。
        if (CanAppend(
                _renderedChunks,
                chunks,
                _renderedDocument,
                _renderedDark == ThemeManager.IsDark,
                _renderedNesting == NestingLevel,
                out _))
        {
            _ = AppendChunksAsync(chunks);
            return;
        }

        if (IsRunning && _lastHtmlBytes > NavigateToStringLimit)
        {
            var elapsed = DateTime.UtcNow - _lastLargeRender;
            if (elapsed < LargeRenderInterval)
            {
                // 大结果每 750ms 最多重建/落盘一次；运行结束后由状态变化触发最终渲染。
                ScheduleRebuildAfter(LargeRenderInterval - elapsed);
                return;
            }
        }

        var html = BuildHtml(chunks);
        _lastHtmlBytes = Encoding.UTF8.GetByteCount(html);
        if (_lastHtmlBytes > NavigateToStringLimit)
        {
            _lastLargeRender = DateTime.UtcNow;
        }

        var navigated = NavigateToHtml(html, _lastHtmlBytes);
        _renderedDocument = navigated;
        _renderedChunks = navigated ? chunks.ToArray() : Array.Empty<ResultChunk>();
        _renderedDark = ThemeManager.IsDark;
        _renderedNesting = NestingLevel;

        if (!navigated && !_webViewReady)
        {
            // 浏览器进程不可用（崩溃后 WebView 控件彻底失效）：上面的可见性是在「WebView 可用」
            // 的前提下设的，这里必须翻回来，否则画面停在「WebView 显示但一片空白」——
            // 用户看到的结果区是空的，而不是「降级后的文本」。
            GridHost.Visibility = Visibility.Collapsed;
            WebView.Visibility = Visibility.Collapsed;
            FallbackBox.Visibility = Visibility.Visible;
            FallbackBox.Text = BuildFallbackText(chunks);
        }
    }

    /// <summary>页面上已经是 <paramref name="chunks"/> 这一批块（含主题与折叠层级）。</summary>
    private bool SamePage(IReadOnlyList<ResultChunk> chunks)
    {
        if (!_renderedDocument
            || chunks.Count == 0
            || chunks.Count != _renderedChunks.Count
            || _renderedDark != ThemeManager.IsDark
            || _renderedNesting != NestingLevel)
        {
            return false;
        }

        for (var i = 0; i < chunks.Count; i++)
        {
            if (!ReferenceEquals(chunks[i], _renderedChunks[i]))
            {
                return false;
            }
        }

        return true;
    }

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
