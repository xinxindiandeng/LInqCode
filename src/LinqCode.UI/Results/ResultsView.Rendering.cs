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

}
