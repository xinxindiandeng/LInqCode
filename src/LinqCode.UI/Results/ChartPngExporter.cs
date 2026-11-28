using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LinqCode.Core.Charts;

namespace LinqCode.UI.Results;

/// <summary>
/// WPF 侧的绘图设备：把内核的绘制指令落到 <see cref="DrawingContext"/> 上。
/// </summary>
/// <remarks>
/// 与 Avalonia 侧（<c>LinqCode.Arc.Rendering.AvaloniaChartCanvas</c>）一一对应：两边都只回答
/// 「一条线怎么落笔」，画什么、按什么顺序由内核 <see cref="ChartPainter"/> 决定。
/// <para>
/// 字体沿用结果页 SVG 的同一族（<c>Segoe UI, Microsoft YaHei</c>）：同一张脚本在界面上看到的
/// 字与导出的 PNG 一致，不会出现「导出的图字变窄了、图例换行位置不一样」。
/// </para>
/// </remarks>
internal sealed class WpfChartCanvas : IChartCanvas
{
    /// <summary>基线到文本框顶部的距离，按字号比例算（与 Avalonia 设备同一经验值）。</summary>
    private const double AscentRatio = 0.97;

    /// <summary>导出按 96 DPI 走：位图没有逻辑尺寸，跟显示器缩放挂钩会让同一张图在不同机器上不一样。</summary>
    private const double PixelsPerDip = 1.0;

    private static readonly FontFamily ExportFont = new(ChartExport.FontStack);

    private readonly DrawingContext _context;

    public WpfChartCanvas(DrawingContext context, double width, double height)
    {
        _context = context;
        Width = width;
        Height = height;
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
        var rect = new Rect(x, y, width, height);
        if (cornerRadius > 0)
        {
            _context.DrawRoundedRectangle(Brush(color, opacity), null, rect, cornerRadius, cornerRadius);
        }
        else
        {
            _context.DrawRectangle(Brush(color, opacity), null, rect);
        }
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

        var pen = new Pen(Brush(color, opacity), strokeWidth)
        {
            StartLineCap = roundJoin ? PenLineCap.Round : PenLineCap.Flat,
            EndLineCap = roundJoin ? PenLineCap.Round : PenLineCap.Flat,
            LineJoin = roundJoin ? PenLineJoin.Round : PenLineJoin.Miter,
        };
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
            : new Pen(Brush(stroke), strokeWidth)
            {
                LineJoin = roundJoin ? PenLineJoin.Round : PenLineJoin.Miter,
            };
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
            path.BeginFigure(new Point(points[0].X, points[0].Y), true, true);
            for (var i = 1; i < points.Count; i++)
            {
                path.LineTo(new Point(points[i].X, points[i].Y), true, true);
            }

            path.LineTo(new Point(points[^1].X, baselineY), true, true);
            path.LineTo(new Point(points[0].X, baselineY), true, true);
        }

        geometry.Freeze();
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
            path.BeginFigure(new Point(centerX, centerY), true, true);
            path.LineTo(start, true, true);
            path.ArcTo(
                end,
                new Size(radius, radius),
                0,
                sweepAngle > 180,
                SweepDirection.Clockwise,
                true,
                true);
        }

        geometry.Freeze();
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
            new Typeface(ExportFont, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            fontSize,
            Brush(color, opacity),
            PixelsPerDip);

        var left = anchor switch
        {
            ChartTextAnchor.Middle => x - (formatted.Width / 2),
            ChartTextAnchor.End => x - formatted.Width,
            _ => x,
        };

        if (rotateDegrees != 0)
        {
            // WPF 的 PushTransform 没有作用域对象，必须手动 Pop。
            _context.PushTransform(new RotateTransform(rotateDegrees, x, y));
        }

        _context.DrawText(formatted, new Point(left, y - (fontSize * AscentRatio)));

        if (rotateDegrees != 0)
        {
            _context.Pop();
        }
    }

    // ------------------------------------------------------------------ 内部

    private static SolidColorBrush Brush(string color, double opacity = 1)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        if (opacity is > 0 and < 1)
        {
            brush.Opacity = opacity;
        }

        brush.Freeze();
        return brush;
    }

    private static StreamGeometry BuildPath(IReadOnlyList<ChartPointPlot> points, bool close)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(points[0].X, points[0].Y), true, close);
            for (var i = 1; i < points.Count; i++)
            {
                path.LineTo(new Point(points[i].X, points[i].Y), true, true);
            }
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>0 度在 12 点方向、顺时针为正（与 SVG / 内核同一约定）。</summary>
    private static Point PointOnCircle(double cx, double cy, double radius, double degrees)
    {
        var radians = (degrees - 90) * Math.PI / 180;
        return new Point(cx + (radius * Math.Cos(radians)), cy + (radius * Math.Sin(radians)));
    }
}

/// <summary>
/// 把图表写成一枚 PNG 文件（WPF 侧）。
/// </summary>
/// <remarks>
/// 与 Avalonia 侧的 <c>ChartPngWriter</c> 职责完全对称：命名/尺寸/配色/顺序都在内核，
/// 这里只开一块 <see cref="RenderTargetBitmap"/>、把指令画上去、用平台编码器存盘。
/// 不做「截 WebView」——WebView2 没有把整页导成位图的 API，而截可见区域既拿不到
/// 720×420 的固定尺寸、也会把页签条与滚动条一起截进去。
/// </remarks>
internal static class ChartPngExporter
{
    /// <summary>写多张图；单张写 <paramref name="targetPath"/>，多张按 <c>-01</c> 序号展开。</summary>
    public static IReadOnlyList<string> WriteAll(
        IReadOnlyList<ChartSpec?> specs,
        string targetPath,
        bool dark,
        double width = ChartExport.DefaultWidth,
        double height = ChartExport.DefaultHeight)
    {
        var paths = ChartExport.ExpandTargets(specs.Count, targetPath, ChartExport.PngExtension);
        for (var i = 0; i < paths.Count; i++)
        {
            Write(paths[i], specs[i], dark, width, height);
        }

        return paths;
    }

    /// <summary>写单张。</summary>
    /// <returns>写出的字节数，便于状态栏报一句。</returns>
    public static long Write(
        string path,
        ChartSpec? spec,
        bool dark,
        double width = ChartExport.DefaultWidth,
        double height = ChartExport.DefaultHeight)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // 尺寸取整：位图没有小数像素，四舍五入后再交给内核 —— 布局必须按最终像素尺寸算。
        var pixelWidth = Math.Max((int)Math.Round(width), 120);
        var pixelHeight = Math.Max((int)Math.Round(height), 90);

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var canvas = new WpfChartCanvas(context, pixelWidth, pixelHeight);
            ChartExport.Paint(canvas, spec, dark);
        }

        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        return new FileInfo(path).Length;
    }
}
