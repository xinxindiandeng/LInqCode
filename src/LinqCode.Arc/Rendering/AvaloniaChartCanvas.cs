using System.Globalization;
using Avalonia;
using Avalonia.Media;
using LinqCode.Core.Charts;

namespace LinqCode.Arc.Rendering;

/// <summary>
/// Avalonia 侧的绘图设备：把内核的绘制指令落到 <see cref="DrawingContext"/> 上。
/// </summary>
/// <remarks>
/// 只做「一条线怎么落笔」，不决定画什么、也不决定顺序 —— 那是 <see cref="ChartPainter"/> 的事。
/// 这样导出的 PNG 与 WPF 端、与结果页里的 SVG 是同一张图，而不是三张各自实现、细节略有出入的图。
/// <para>
/// 坐标约定与 SVG 一致：<see cref="DrawText"/> 的 <c>y</c> 是基线。Avalonia 的
/// <see cref="FormattedText"/> 以文本框左上角为原点，因此这里统一减掉一个经验上升高度
/// （Inter / 微软雅黑的 ascent 约 0.97 em）。字号 10.5 时约 10.2px，正好让文字在刻度线上居中。
/// </para>
/// </remarks>
internal sealed class AvaloniaChartCanvas : IChartCanvas
{
    /// <summary>基线到文本框顶部的距离，按字号比例算（见类型注释）。</summary>
    private const double AscentRatio = 0.97;

    private readonly DrawingContext _context;
    private readonly Typeface _regular;
    private readonly Typeface _bold;

    /// <param name="context">目标绘制上下文。</param>
    /// <param name="width">画布宽度（px）。</param>
    /// <param name="height">画布高度（px）。</param>
    /// <param name="family">
    /// 字体族。<c>null</c> 用内核 <see cref="ChartExport.FontStack"/> —— 导出 PNG 必须走这条，
    /// 两端导出的图才会同字形。界面自绘传主题字体：屏幕上要跟随主题，导出的文件要跨端一致，
    /// 这两件事本来就不该用同一个字体栈。
    /// </param>
    public AvaloniaChartCanvas(DrawingContext context, double width, double height, FontFamily? family = null)
    {
        _context = context;
        Width = width;
        Height = height;

        family ??= FontFamily.Parse(ChartExport.FontStack);
        _regular = new Typeface(family, FontStyle.Normal, FontWeight.Normal);
        _bold = new Typeface(family, FontStyle.Normal, FontWeight.SemiBold);
    }

    public double Width { get; }

    public double Height { get; }

    public void FillRect(
        double x,
        double y,
        double width,
        double height,
        string color,
        double opacity = 1,
        double cornerRadius = 0,
        string? tooltip = null)
    {
        // tooltip 是矢量图才有的东西，位图端忽略：PNG 上没有悬浮。
        _context.FillRectangle(Brush(color, opacity), new Rect(x, y, width, height), (float)cornerRadius);
    }

    public void FillCircle(double centerX, double centerY, double radius, string color, double opacity = 1) =>
        _context.DrawEllipse(Brush(color, opacity), null, new Point(centerX, centerY), radius, radius);

    public void DrawCircle(
        double centerX,
        double centerY,
        double radius,
        string fill,
        string stroke,
        double strokeWidth,
        string? tooltip = null) =>
        _context.DrawEllipse(
            Brush(fill),
            new Pen(Brush(stroke), strokeWidth),
            new Point(centerX, centerY),
            radius,
            radius);

    public void DrawLine(
        double x1,
        double y1,
        double x2,
        double y2,
        string color,
        double opacity = 1,
        double strokeWidth = 1) =>
        _context.DrawLine(new Pen(Brush(color, opacity), strokeWidth), new Point(x1, y1), new Point(x2, y2));

    public void StrokePolyline(
        IReadOnlyList<ChartPointPlot> points,
        string color,
        double strokeWidth,
        double opacity = 1,
        bool close = false,
        bool roundJoin = false)
    {
        if (points.Count == 0)
        {
            return;
        }

        var pen = new Pen(
            Brush(color, opacity),
            strokeWidth,
            lineCap: roundJoin ? PenLineCap.Round : PenLineCap.Flat,
            lineJoin: roundJoin ? PenLineJoin.Round : PenLineJoin.Miter);
        _context.DrawGeometry(null, pen, BuildPath(points, close));
    }

    public void FillPolygon(
        IReadOnlyList<ChartPointPlot> points,
        string fill,
        double fillOpacity = 1,
        string? stroke = null,
        double strokeWidth = 0,
        string? tooltip = null,
        bool roundJoin = false)
    {
        if (points.Count == 0)
        {
            return;
        }

        var pen = string.IsNullOrEmpty(stroke) || strokeWidth <= 0
            ? null
            : new Pen(Brush(stroke), strokeWidth, lineJoin: roundJoin ? PenLineJoin.Round : PenLineJoin.Miter);
        _context.DrawGeometry(Brush(fill, fillOpacity), pen, BuildPath(points, true));
    }

    public void FillArea(IReadOnlyList<ChartPointPlot> points, double baselineY, string fill, double opacity)
    {
        if (points.Count == 0)
        {
            return;
        }

        // 闭合到底线：基线由内核夹进绘图区，这里不再判断正负号。
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(points[0].X, points[0].Y), true);
            for (var i = 1; i < points.Count; i++)
            {
                path.LineTo(new Point(points[i].X, points[i].Y));
            }

            path.LineTo(new Point(points[^1].X, baselineY));
            path.LineTo(new Point(points[0].X, baselineY));
            path.EndFigure(true);
        }

        _context.DrawGeometry(Brush(fill, opacity), null, geometry);
    }

    public void FillPie(
        double centerX,
        double centerY,
        double radius,
        double startAngle,
        double sweepAngle,
        string fill,
        string stroke,
        double strokeOpacity,
        double strokeWidth)
    {
        var start = PointOnCircle(centerX, centerY, radius, startAngle);
        var end = PointOnCircle(centerX, centerY, radius, startAngle + sweepAngle);

        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(centerX, centerY), true);
            path.LineTo(start);
            path.ArcTo(
                end,
                new Size(radius, radius),
                0,
                sweepAngle > 180,
                SweepDirection.Clockwise);
            path.EndFigure(true);
        }

        _context.DrawGeometry(Brush(fill), new Pen(Brush(stroke, strokeOpacity), strokeWidth), geometry);
    }

    public void DrawText(
        string text,
        double x,
        double y,
        double fontSize,
        string color,
        double opacity = 1,
        ChartTextAnchor anchor = ChartTextAnchor.Start,
        bool bold = false,
        double rotateDegrees = 0)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            bold ? _bold : _regular,
            fontSize,
            Brush(color, opacity));

        var left = anchor switch
        {
            ChartTextAnchor.Middle => x - (formatted.Width / 2),
            ChartTextAnchor.End => x - formatted.Width,
            _ => x,
        };

        var origin = new Point(left, y - (fontSize * AscentRatio));
        if (rotateDegrees == 0)
        {
            _context.DrawText(formatted, origin);
            return;
        }

        // PushTransform 返回可释放的作用域对象：用 using 保证异常时也把变换弹出来。
        using (_context.PushTransform(RotationAbout(x, y, rotateDegrees)))
        {
            _context.DrawText(formatted, origin);
        }
    }

    // ------------------------------------------------------------------ 内部

    private static IBrush Brush(string color, double opacity = 1)
    {
        var parsed = Color.Parse(color);
        return new SolidColorBrush(parsed, opacity);
    }

    private static StreamGeometry BuildPath(IReadOnlyList<ChartPointPlot> points, bool close)
    {
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        path.BeginFigure(new Point(points[0].X, points[0].Y), true);
        for (var i = 1; i < points.Count; i++)
        {
            path.LineTo(new Point(points[i].X, points[i].Y));
        }

        path.EndFigure(close);
        return geometry;
    }

    /// <summary>绕 (x, y) 顺时针旋转：先转、再把该点平移回原处。</summary>
    private static Matrix RotationAbout(double x, double y, double degrees)
    {
        var radians = degrees * Math.PI / 180;
        var rotation = Matrix.CreateRotation(radians);
        var moved = new Point(x, y).Transform(rotation);
        return rotation * Matrix.CreateTranslation(x - moved.X, y - moved.Y);
    }

    /// <summary>0 度在 12 点方向、顺时针为正（与 SVG / 内核同一约定）。</summary>
    private static Point PointOnCircle(double cx, double cy, double radius, double degrees)
    {
        var radians = (degrees - 90) * Math.PI / 180;
        return new Point(cx + (radius * Math.Cos(radians)), cy + (radius * Math.Sin(radians)));
    }
}
