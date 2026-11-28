using System.Text;
using LinqCode.Core.Charts;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 绘制程序的验收：断的是「画了什么、什么颜色、什么顺序」，而不是像素。
/// </summary>
/// <remarks>
/// 【为什么要一个记录设备】<see cref="ChartPainter"/> 是三个出口（结果页 SVG、Avalonia 自绘、
/// 两端导出的 PNG）唯一一份画法。它一旦漏掉一段（比如漏斗段内文字、右轴刻度），
/// SVG 断言只覆盖其中一个出口，另外两个出口的截图看着仍然「像一张图」。
/// 记录设备把每次落笔记成一条文本，于是「有没有画」变成可断言的字符串，
/// 还能顺带钉住顺序（图例必须最后画）。
/// </remarks>
public sealed class ChartPainterTests
{
    [Fact]
    public void LineChartDrawsBackgroundGridBandsPolylineAndMarkers()
    {
        var canvas = Paint(LineSpec(), 640, 320);

        Assert.Contains("rect 0,0,640,320 fill=#FFFFFF", canvas.Log);
        Assert.Contains("line", canvas.Log);
        Assert.Contains("opacity=0.14", canvas.Log);
        Assert.Contains("polyline 3 pts", canvas.Log);
        Assert.Contains("circle", canvas.Log);
        Assert.Contains("tooltip=订单金额 · 一月：120", canvas.Log);
        // 横轴标签与图例都来自同一份截断规则。
        Assert.Contains(canvas.Texts, t => t.Text == "一月");
        Assert.Contains(canvas.Texts, t => t.Text == "订单金额");
    }

    [Fact]
    public void BarChartPutsTooltipsOnBarsInsteadOfPointMarkers()
    {
        var canvas = Paint(BarSpec(), 640, 320);

        Assert.Contains("rect", canvas.Log);
        Assert.Contains("tooltip=订单金额 · 一月：120", canvas.Log);
        // 柱状图的「可命中点」是柱子本身，不再叠一圈圆点。
        Assert.DoesNotContain("circle", canvas.Log);
    }

    [Fact]
    public void DualAxisAnchorsRightTicksToTheRightEdgeAndTagsSecondarySeries()
    {
        var canvas = Paint(DualAxisSpec(), 640, 320);

        // 右轴刻度写在绘图区右侧、左对齐；左轴刻度在左侧、右对齐。
        var right = canvas.Texts.Where(t => t.X > 500).ToList();
        Assert.NotEmpty(right);
        Assert.All(right, t => Assert.Equal(ChartTextAnchor.Start, t.Anchor));
        Assert.Contains(canvas.Texts, t => t.X < 100 && t.Anchor == ChartTextAnchor.End);

        // 图例与悬浮提示都要标出「读的是右轴」，否则两个数字分不清单位。
        Assert.Contains(canvas.Texts, t => t.Text.Contains(ChartSvg.SecondarySuffix, StringComparison.Ordinal));
        Assert.Contains(ChartSvg.SecondarySuffix, canvas.Log);
    }

    [Fact]
    public void FunnelWritesWhiteBoldLabelsInsideStepsAndPercentInLegend()
    {
        var canvas = Paint(FunnelSpec(), 480, 320);

        // 段内文字固定白字加粗：底色是饱和的系列色，用前景色会深底白字/浅底深字各一半。
        var inline = canvas.Texts.Where(t => t.Color == "#FFFFFF").ToList();
        Assert.NotEmpty(inline);
        Assert.All(inline, t => Assert.True(t.Bold));
        Assert.All(inline, t => Assert.Equal(ChartTextAnchor.Middle, t.Anchor));

        // 图例带占比：1200 / (1200 + 640 + 80) = 62.5%。
        Assert.Contains(canvas.Texts, t => t.Text.Contains("62.5%", StringComparison.Ordinal));
    }

    [Fact]
    public void RadarWithFewerThanThreeAxesPrintsHintAndNoPolygon()
    {
        var canvas = Paint(RadarSpec(2), 480, 320);

        Assert.Contains(canvas.Texts, t => t.Text == ChartSvg.RadarHint);
        Assert.DoesNotContain("polygon", canvas.Log);
    }

    [Fact]
    public void SingleSlicePieDrawsCircleBecauseArcCannotCloseOnItself()
    {
        var spec = new ChartSpec(
            null,
            ChartKind.Pie,
            [new ChartSeries("s", [new ChartPoint("全部", 42)])]);

        var canvas = Paint(spec, 300, 200);

        Assert.Contains("circle", canvas.Log);
        Assert.DoesNotContain("pie", canvas.Log);
    }

    [Fact]
    public void EmptySpecPaintsBackgroundAndHintOnly()
    {
        var canvas = Paint(null, 300, 200);

        Assert.Contains("rect 0,0,300,200", canvas.Log);
        Assert.Contains(canvas.Texts, t => t.Text == ChartSvg.EmptyHint);
        // 没有数据时不能留下半张残图的线条。
        Assert.DoesNotContain("line", canvas.Log);
        Assert.DoesNotContain("polyline", canvas.Log);
    }

    [Fact]
    public void ScatterMarkersAreFilledWithSeriesColor()
    {
        var spec = new ChartSpec(
            "两次测量",
            ChartKind.Scatter,
            [new ChartSeries("A", [new ChartPoint("一", 3), new ChartPoint("二", 9)])]);

        var canvas = Paint(spec, 480, 260);

        Assert.Contains("circle", canvas.Log);
        Assert.Contains($"fill={ChartPalette.Light[0]}", canvas.Log);
        // 散点没有连线：只有点位可依。
        Assert.DoesNotContain("polyline", canvas.Log);
    }

    [Fact]
    public void LegendIsPaintedLastSoItCannotBeCoveredByShapes()
    {
        var canvas = Paint(RadarSpec(4), 480, 320);

        // 雷达系列名只在图例里出现一次（轴名是「轴0…」），拿它当图例落笔的锚点。
        var polygon = canvas.Log.IndexOf("polygon", StringComparison.Ordinal);
        var legend = canvas.Log.LastIndexOf("text '后端'", StringComparison.Ordinal);
        Assert.True(polygon >= 0 && legend > polygon, "图例必须在数据多边形之后画");
    }

    // ------------------------------------------------------------------ 工具

    private static RecordingCanvas Paint(ChartSpec? spec, double width, double height)
    {
        var canvas = new RecordingCanvas(width, height);
        ChartPainter.Paint(canvas, spec, ChartPalette.Light, "#1F2328", "#FFFFFF");
        return canvas;
    }

    private static ChartSpec LineSpec() => new(
        "月度订单",
        ChartKind.Line,
        [new ChartSeries("订单金额", [new ChartPoint("一月", 120), new ChartPoint("二月", 180), new ChartPoint("三月", 150)])]);

    private static ChartSpec BarSpec() => new(
        "月度订单",
        ChartKind.Bar,
        [new ChartSeries("订单金额", [new ChartPoint("一月", 120), new ChartPoint("二月", 180)])]);

    private static ChartSpec DualAxisSpec() => new(
        "收入与毛利率",
        ChartKind.Line,
        [
            new ChartSeries("收入", [new ChartPoint("一月", 320), new ChartPoint("二月", 420)]),
            new ChartSeries("毛利率", [new ChartPoint("一月", 0.31), new ChartPoint("二月", 0.4)]) { Axis = 1 },
        ]);

    private static ChartSpec FunnelSpec() => new(
        "转化",
        ChartKind.Funnel,
        [new ChartSeries("漏斗", [new ChartPoint("曝光", 1200), new ChartPoint("点击", 640), new ChartPoint("下单", 80)])]);

    private static ChartSpec RadarSpec(int categories) => new(
        "能力",
        ChartKind.Radar,
        [
            new ChartSeries("后端", Enumerable.Range(0, categories)
                .Select(i => new ChartPoint($"轴{i}", 60 + i))
                .ToArray()),
        ]);

    /// <summary>把每次落笔记成一行文本的记录设备；文字另存一份带锚点与颜色，便于断言排版。</summary>
    private sealed class RecordingCanvas : IChartCanvas
    {
        private readonly StringBuilder _log = new();

        public RecordingCanvas(double width, double height)
        {
            Width = width;
            Height = height;
        }

        public double Width { get; }

        public double Height { get; }

        public string Log => _log.ToString();

        public List<(string Text, double X, ChartTextAnchor Anchor, string Color, bool Bold)> Texts { get; } = [];

        public void FillRect(
            double x,
            double y,
            double width,
            double height,
            string color,
            double opacity = 1,
            double cornerRadius = 0,
            string? tooltip = null) =>
            Append($"rect {N(x)},{N(y)},{N(width)},{N(height)} fill={color} opacity={N(opacity)}",
                cornerRadius > 0 ? $" radius={N(cornerRadius)}" : null,
                tooltip);

        public void FillCircle(double centerX, double centerY, double radius, string color, double opacity = 1) =>
            Append($"circle {N(centerX)},{N(centerY)} r={N(radius)} fill={color} opacity={N(opacity)}");

        public void DrawCircle(
            double centerX,
            double centerY,
            double radius,
            string fill,
            string stroke,
            double strokeWidth,
            string? tooltip = null) =>
            Append(
                $"circle {N(centerX)},{N(centerY)} r={N(radius)} fill={fill} stroke={stroke} width={N(strokeWidth)}",
                null,
                tooltip);

        public void DrawLine(
            double x1,
            double y1,
            double x2,
            double y2,
            string color,
            double opacity = 1,
            double strokeWidth = 1) =>
            Append($"line {N(x1)},{N(y1)}-{N(x2)},{N(y2)} stroke={color} opacity={N(opacity)} width={N(strokeWidth)}");

        public void StrokePolyline(
            IReadOnlyList<ChartPointPlot> points,
            string color,
            double strokeWidth,
            double opacity = 1,
            bool close = false,
            bool roundJoin = false) =>
            Append($"polyline {points.Count} pts stroke={color} width={N(strokeWidth)} close={close} round={roundJoin}");

        public void FillPolygon(
            IReadOnlyList<ChartPointPlot> points,
            string fill,
            double fillOpacity = 1,
            string? stroke = null,
            double strokeWidth = 0,
            string? tooltip = null,
            bool roundJoin = false) =>
            Append(
                $"polygon {points.Count} pts fill={fill} opacity={N(fillOpacity)} stroke={stroke ?? "none"} width={N(strokeWidth)}",
                null,
                tooltip);

        public void FillArea(IReadOnlyList<ChartPointPlot> points, double baselineY, string fill, double opacity) =>
            Append($"area {points.Count} pts baseline={N(baselineY)} fill={fill} opacity={N(opacity)}");

        public void FillPie(
            double centerX,
            double centerY,
            double radius,
            double startAngle,
            double sweepAngle,
            string fill,
            string stroke,
            double strokeOpacity,
            double strokeWidth) =>
            Append($"pie {N(startAngle)}+{N(sweepAngle)} fill={fill} stroke={stroke}");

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
            Texts.Add((text, x, anchor, color, bold));
            Append(
                $"text '{text}' at {N(x)},{N(y)} size={N(fontSize)} color={color} anchor={anchor} bold={bold}",
                rotateDegrees == 0 ? null : $" rotate={N(rotateDegrees)}");
        }

        private void Append(string line, string? suffix = null, string? tooltip = null)
        {
            _log.Append(line);
            if (suffix is not null)
            {
                _log.Append(suffix);
            }

            if (!string.IsNullOrEmpty(tooltip))
            {
                _log.Append(" tooltip=").Append(tooltip);
            }

            _log.Append('\n');
        }

        private static string N(double value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }
}
