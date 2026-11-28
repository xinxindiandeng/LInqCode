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

        NavigateToHtml(html, _lastHtmlBytes);
    }

}
