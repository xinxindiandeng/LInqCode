using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Lp.UI.Editor;

public enum TextMarkerType
{
    None,
    Error,
    Warning,
    Info,
    Breakpoint,
    ExecutionLine,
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
    private readonly TextSegmentCollection<TextMarker> _markers;
    private readonly TextView _textView;

    /// <summary>按标记类型缓存画笔：滚动时每次重绘对每条诊断都要用，new Pen 是纯浪费。</summary>
    private readonly Dictionary<TextMarkerType, Pen> _pens = [];

    public TextMarkerService(TextEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _textView = editor.TextArea.TextView;
        _markers = new TextSegmentCollection<TextMarker>(editor.Document);
        _textView.BackgroundRenderers.Add(this);
        _textView.LineTransformers.Add(this);
    }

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
            if (marker.MarkerType == TextMarkerType.ExecutionLine)
            {
                var highlight = Application.Current?.TryFindResource("ExecutionLineBrush") as Brush;
                if (highlight is null)
                {
                    continue;
                }

                foreach (var rectangle in BackgroundGeometryBuilder.GetRectsForSegment(textView, marker))
                {
                    drawingContext.DrawRectangle(
                        highlight,
                        null,
                        new Rect(0, rectangle.Top, Math.Max(rectangle.Width, textView.ActualWidth), rectangle.Height));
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
