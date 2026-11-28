using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace LinqCode.UI.Editor;

public enum TextMarkerType
{
    None,
    Error,
    Warning,
    Info,
    Breakpoint,
    ExecutionLine,

    /// <summary>查找命中的其它位置：淡底块，不与当前命中抢注意力。</summary>
    SearchMatch,

    /// <summary>当前停留的命中位置：更实的底色。</summary>
    SearchMatchCurrent,

    /// <summary>多光标里的附加选区：与当前命中同色，但只表示"这些地方会一起改"。</summary>
    MultiSelection,
}

/// <summary>编辑器装饰段的标记，M4 用于诊断下划线，M5 预留断点/执行行。</summary>
public sealed class TextMarker : TextSegment
{
    public TextMarker(int startOffset, int length, TextMarkerType markerType, string? toolTip)
    {
        StartOffset = startOffset;
        Length = length;
        MarkerType = markerType;
        ToolTip = toolTip;
    }

    public TextMarkerType MarkerType { get; }

    public string? ToolTip { get; }
}

/// <summary>在文本下方绘制波浪线的装饰层，按文档偏移跟踪标记。</summary>
public sealed class TextMarkerService : DocumentColorizingTransformer, IBackgroundRenderer
{
    /// <summary>执行行行首竖条的宽度：与 Arc 的 <c>ExecutionLineRenderer</c> 保持一致。</summary>
    private const double ExecutionLineBarWidth = 3;

    private readonly TextSegmentCollection<TextMarker> _markers;
    private readonly TextView _textView;

    /// <summary>按标记类型缓存画笔：滚动时每次重绘对每条诊断都要用，new Pen 是纯浪费。</summary>
    private readonly Dictionary<TextMarkerType, Pen> _pens = [];

    /// <summary>取主题画刷的替代来源：离屏测试没有 <see cref="Application"/>，靠它注入同一份资源字典。</summary>
    private readonly Func<string, Brush?>? _resources;

    public TextMarkerService(TextEditor editor, Func<string, Brush?>? resources = null)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _textView = editor.TextArea.TextView;
        _markers = new TextSegmentCollection<TextMarker>(editor.Document);
        _resources = resources;
        _textView.BackgroundRenderers.Add(this);
        _textView.LineTransformers.Add(this);
    }

    /// <summary>按 key 取主题画刷；没有注入来源时走应用级资源。</summary>
    private Brush? Resource(string key) =>
        _resources is not null
            ? _resources(key)
            : Application.Current?.TryFindResource(key) as Brush;

    public KnownLayer Layer => KnownLayer.Selection;

    public TextMarker Create(int startOffset, int length, TextMarkerType markerType, string? toolTip = null)
    {
        var marker = new TextMarker(startOffset, Math.Max(1, length), markerType, toolTip);
        _markers.Add(marker);
        Redraw();
        return marker;
    }

    public void RemoveAll(Func<TextMarker, bool> predicate)
    {
        var removed = false;
        foreach (var marker in _markers.Where(predicate).ToList())
        {
            _markers.Remove(marker);
            removed = true;
        }

        if (removed)
        {
            Redraw();
        }
    }

    public void Redraw() => _textView.InvalidateVisual();

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is null || !textView.VisualLinesValid)
        {
            return;
        }

        var visualLines = textView.VisualLines;
        if (visualLines.Count == 0)
        {
            return;
        }

        var viewStart = visualLines[0].FirstDocumentLine.Offset;
        var viewEnd = visualLines[^1].LastDocumentLine.EndOffset;
        var length = Math.Max(0, viewEnd - viewStart);

        foreach (var marker in _markers.FindOverlappingSegments(viewStart, length))
        {
            // 查找命中画成色块（而不是波浪线）：它标的是"这里有一处字"，不是"这里有问题"。
            if (marker.MarkerType is TextMarkerType.SearchMatch or TextMarkerType.SearchMatchCurrent
                or TextMarkerType.MultiSelection)
            {
                var matchBrush = Resource(marker.MarkerType == TextMarkerType.SearchMatch
                    ? "SearchMatchBrush"
                    : "SearchMatchCurrentBrush");
                if (matchBrush is null)
                {
                    continue;
                }

                foreach (var rectangle in BackgroundGeometryBuilder.GetRectsForSegment(textView, marker))
                {
                    drawingContext.DrawRoundedRectangle(
                        matchBrush,
                        null,
                        new Rect(rectangle.Left - 1, rectangle.Top, rectangle.Width + 2, rectangle.Height),
                        2,
                        2);
                }

                continue;
            }

            if (marker.MarkerType == TextMarkerType.ExecutionLine)
            {
                var highlight = Resource("ExecutionLineBrush");
                if (highlight is null)
                {
                    continue;
                }

                // 行首竖条：淡底叠在代码背景上对比太弱，真正让人一眼找到「停在哪」的是这条边条。
                var bar = Resource("ExecutionLineMarkerBrush");
                foreach (var rectangle in BackgroundGeometryBuilder.GetRectsForSegment(textView, marker))
                {
                    drawingContext.DrawRectangle(
                        highlight,
                        null,
                        new Rect(0, rectangle.Top, Math.Max(rectangle.Width, textView.ActualWidth), rectangle.Height));

                    if (bar is not null)
                    {
                        drawingContext.DrawRectangle(
                            bar,
                            null,
                            new Rect(0, rectangle.Top, ExecutionLineBarWidth, rectangle.Height));
                    }
                }

                continue;
            }

            var brush = BrushFor(marker.MarkerType);
            if (brush is null)
            {
                continue;
            }

            var pen = PenFor(marker.MarkerType, brush);
            foreach (var rectangle in BackgroundGeometryBuilder.GetRectsForSegment(textView, marker))
            {
                DrawSquiggle(drawingContext, pen, rectangle);
            }
        }
    }

    /// <summary>同类型标记复用同一支笔；主题换色时 <see cref="BrushFor"/> 会拿到新实例，这里按引用复核。</summary>
    private Pen PenFor(TextMarkerType markerType, Brush brush)
    {
        if (_pens.TryGetValue(markerType, out var cached) && ReferenceEquals(cached.Brush, brush))
        {
            return cached;
        }

        var pen = new Pen(brush, 1.2);
        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        _pens[markerType] = pen;
        return pen;
    }

    protected override void ColorizeLine(DocumentLine line)
    {
    }

    private static Brush? BrushFor(TextMarkerType markerType)
    {
        var resourceKey = markerType switch
        {
            TextMarkerType.Error => "ErrorBrush",
            TextMarkerType.Warning => "WarningBrush",
            TextMarkerType.Info => "InfoBrush",
            _ => null,
        };

        return resourceKey is null
            ? null
            : Application.Current?.TryFindResource(resourceKey) as Brush;
    }

    private static void DrawSquiggle(DrawingContext context, Pen pen, Rect rectangle)
    {
        var geometry = new StreamGeometry();
        using (var stream = geometry.Open())
        {
            var baseline = rectangle.Bottom - 2;
            stream.BeginFigure(new Point(rectangle.Left, baseline), false, false);
            var up = true;
            for (var x = rectangle.Left; x < rectangle.Right; x += 2)
            {
                stream.LineTo(new Point(Math.Min(x + 2, rectangle.Right), up ? baseline - 1.5 : baseline), true, false);
                up = !up;
            }
        }

        geometry.Freeze();
        context.DrawGeometry(null, pen, geometry);
    }
}
