using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace LinqCode.UI.Results;

/// <summary>
/// 关系图绘制器：一次渲染只提交两个几何（连线 + 箭头）与若干方框，
/// 标签用 <see cref="FormattedText"/> 缓存，避免拖动/缩放时反复排版。
/// </summary>
internal sealed class SyntaxGraphRenderer
{
    private const double LabelFontSize = 11;
    private const double BoxRadius = 3;
    private const double ArrowHalfWidth = 3.4;
    private const double ArrowHeight = 4.6;

    private static readonly Typeface Mono = new(
        new FontFamily("Cascadia Mono, Consolas"),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);

    private readonly Dictionary<string, FormattedText> _labels = new(StringComparer.Ordinal);

    public void Reset() => _labels.Clear();

    /// <summary>按真实字体测量标签宽度：方框宽度与文字同源，避免估算偏差导致省略号。</summary>
    public double MeasureLabel(string text, double pixelsPerDip)
    {
        var formatted = Label(text, Brushes.Black, pixelsPerDip);
        formatted.MaxTextWidth = 10000;
        formatted.Trimming = TextTrimming.None;
        return Math.Clamp(
            formatted.Width + 16,
            SyntaxGraphLayout.MinBoxWidth,
            SyntaxGraphLayout.MaxBoxWidth);
    }

    public void Draw(
        DrawingContext dc,
        SyntaxGraphLayout layout,
        SyntaxGraphPalette palette,
        int selectedRow,
        int hoverRow,
        double pixelsPerDip,
        Size viewport,
        string emptyText)
    {
        if (layout.IsEmpty)
        {
            DrawCentered(dc, palette.MutedText, emptyText, pixelsPerDip, viewport);
            return;
        }

        var pen = new Pen(palette.Edge, 1);
        pen.Freeze();
        dc.DrawGeometry(null, pen, BuildConnectors(layout));
        dc.DrawGeometry(palette.Edge, null, BuildArrows(layout));

        foreach (var box in layout.Boxes)
        {
            DrawBox(dc, box, palette, selectedRow, hoverRow, pixelsPerDip);
        }
    }

    /// <summary>画布坐标 → 屏幕坐标，供视图做命中测试与定位。</summary>
    public static Point ToScreen(Point content, double scale, Vector pan) =>
        new((content.X * scale) + pan.X, (content.Y * scale) + pan.Y);

    private static StreamGeometry BuildConnectors(SyntaxGraphLayout layout)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        foreach (var edge in layout.Edges)
        {
            context.BeginFigure(edge.Start, isFilled: false, isClosed: false);
            context.LineTo(new Point(edge.Start.X, edge.ElbowY), isStroked: true, isSmoothJoin: false);
            context.LineTo(new Point(edge.End.X, edge.ElbowY), isStroked: true, isSmoothJoin: false);
            context.LineTo(edge.End, isStroked: true, isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    private static StreamGeometry BuildArrows(SyntaxGraphLayout layout)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        foreach (var edge in layout.Edges)
        {
            context.BeginFigure(
                new Point(edge.End.X - ArrowHalfWidth, edge.End.Y - ArrowHeight),
                isFilled: true,
                isClosed: true);
            context.LineTo(new Point(edge.End.X + ArrowHalfWidth, edge.End.Y - ArrowHeight), true, false);
            context.LineTo(new Point(edge.End.X, edge.End.Y), true, false);
        }

        geometry.Freeze();
        return geometry;
    }

    private void DrawBox(
        DrawingContext dc,
        SyntaxGraphBox box,
        SyntaxGraphPalette palette,
        int selectedRow,
        int hoverRow,
        double pixelsPerDip)
    {
        var role = box.Input.Role;
        var isSelected = box.Input.RowIndex == selectedRow;
        var isHover = box.Input.RowIndex == hoverRow;
        var border = isSelected || isHover ? palette.Selection : palette.BorderOf(role);
        var pen = new Pen(border, isSelected ? 1.8 : isHover ? 1.3 : 1.0);
        pen.Freeze();
        dc.DrawRoundedRectangle(palette.FillOf(role), pen, box.Bounds, BoxRadius, BoxRadius);

        var label = Label(box.Input.Label, palette.TextOf(role), pixelsPerDip);
        var reserved = box.Input.HasChildren && !box.Input.IsExpanded ? 18 : 10;
        label.MaxTextWidth = Math.Max(8, box.Bounds.Width - reserved);
        label.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(label, new Point(box.Bounds.X + 5, box.Bounds.Y + ((box.Bounds.Height - label.Height) / 2)));

        if (box.Input.HasChildren && !box.Input.IsExpanded)
        {
            DrawCollapsedMark(dc, box.Bounds, border);
        }
    }

    /// <summary>折叠节点右侧的小三角：提示「还有子项未展开」。</summary>
    private static void DrawCollapsedMark(DrawingContext dc, Rect bounds, Brush brush)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            var centerY = bounds.Y + (bounds.Height / 2);
            var right = bounds.Right - 6;
            context.BeginFigure(new Point(right - 3, centerY - 2.4), isFilled: true, isClosed: true);
            context.LineTo(new Point(right + 3, centerY - 2.4), true, false);
            context.LineTo(new Point(right, centerY + 2.6), true, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }

    private FormattedText Label(string text, Brush foreground, double pixelsPerDip)
    {
        if (!_labels.TryGetValue(text, out var formatted))
        {
            formatted = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                Mono,
                LabelFontSize,
                foreground,
                pixelsPerDip);
            _labels[text] = formatted;
        }
        else
        {
            formatted.SetForegroundBrush(foreground);
        }

        return formatted;
    }

    private static void DrawCentered(DrawingContext dc, Brush brush, string text, double pixelsPerDip, Size viewport)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            12,
            brush,
            pixelsPerDip);
        var origin = new Point(
            Math.Max(12, (viewport.Width - formatted.Width) / 2),
            Math.Max(12, (viewport.Height - formatted.Height) / 2));
        dc.DrawText(formatted, origin);
    }
}
