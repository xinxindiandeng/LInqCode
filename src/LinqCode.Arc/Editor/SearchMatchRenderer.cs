using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using LinqCode.Core.Text;

namespace LinqCode.Arc.Editor;

/// <summary>
/// 查找命中高亮：命中处画淡蓝底块，当前停留的一处更实一档。
/// </summary>
/// <remarks>
/// 与 <see cref="ExecutionLineRenderer"/> 同一套坐标来源（<see cref="BackgroundGeometryBuilder.GetRectsForSegment"/>）：
/// 它已经把滚动量算进去，手写 <c>VisualTop - VerticalOffset</c> 滚动后会整段偏移。
/// 只画前若干处由调用方限制——命中上万时逐段建几何会把滚动拖死。
/// </remarks>
public sealed class SearchMatchRenderer : IBackgroundRenderer
{
    private static readonly Color FallbackMatch = Color.Parse("#332F6FEB");
    private static readonly Color FallbackCurrent = Color.Parse("#662F6FEB");

    private readonly TextView _textView;
    private IReadOnlyList<TextMatch> _matches = [];
    private TextMatch? _current;

    public SearchMatchRenderer(TextView textView)
    {
        ArgumentNullException.ThrowIfNull(textView);
        _textView = textView;
        // 深浅色切换后要按新主题重新取色，否则旧色会一直留在屏上。
        _textView.ActualThemeVariantChanged += (_, _) => _textView.InvalidateLayer(KnownLayer.Background);
    }

    public KnownLayer Layer => KnownLayer.Background;

    /// <summary>整体替换命中集合；<paramref name="current"/> 可以是 null（光标不在任何命中上）。</summary>
    public void SetMatches(IReadOnlyList<TextMatch> matches, TextMatch? current)
    {
        _matches = matches;
        _current = current;
        _textView.InvalidateLayer(KnownLayer.Background);
    }

    public void Clear() => SetMatches([], null);

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_matches.Count == 0 || !textView.VisualLinesValid || textView.Document is not { } document)
        {
            return;
        }

        var matchBrush = Resource("SearchMatchBrush", FallbackMatch);
        var currentBrush = Resource("SearchMatchCurrentBrush", FallbackCurrent);

        foreach (var match in _matches)
        {
            if (match.Offset < 0 || match.Length <= 0 || match.End > document.TextLength)
            {
                // 文本改过而命中还没重算：跳过越界项，不抛也不画错位置。
                continue;
            }

            var isCurrent = _current is { } current
                && current.Offset == match.Offset
                && current.Length == match.Length;
            var brush = isCurrent ? currentBrush : matchBrush;
            var segment = new SimpleSegment(match.Offset, match.Length);

            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
            {
                drawingContext.FillRectangle(
                    brush,
                    new Rect(rect.X - 1, rect.Top, rect.Width + 2, rect.Height),
                    2);
            }
        }
    }

    /// <summary>按当前主题取画刷；资源缺失时退回内置色，避免主题半成品导致整块不高亮。</summary>
    private IBrush Resource(string key, Color fallback) =>
        Application.Current is { } app
        && app.TryFindResource(key, _textView.ActualThemeVariant, out var resource)
        && resource is IBrush brush
            ? brush
            : new SolidColorBrush(fallback);
}
