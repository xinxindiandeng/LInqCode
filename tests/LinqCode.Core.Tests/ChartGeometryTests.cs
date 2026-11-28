using LinqCode.Core.Charts;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 图表几何：刻度取整、分类带、柱宽、饼图角度。
/// </summary>
/// <remarks>
/// 这些断言刻意贴着「肉眼能判的数值」写（刻度是 0/20/40…、柱子不越出分类带、扇形合计 360 度），
/// 而不是照抄实现里的常量 —— 否则改一个内边距就要改一堆测试，测试就变成了实现的影子。
/// </remarks>
public sealed class ChartGeometryTests
{
    private static ChartSpec LineSpec() => new(
        "订单金额",
        ChartKind.Line,
        [
            new ChartSeries("华东", [new ChartPoint("一月", 120), new ChartPoint("二月", 180), new ChartPoint("三月", 90)]),
            new ChartSeries("华南", [new ChartPoint("一月", 60), new ChartPoint("二月", 140), new ChartPoint("三月", 200)]),
        ]);

    [Fact]
    public void LineLayoutPutsPointsOnBandCenters()
    {
        var layout = ChartGeometry.Compute(LineSpec(), 640, 320);

        Assert.Equal(3, layout.Bands.Count);
        Assert.Equal(2, layout.Lines.Count);

        // 每个系列 3 个点，且 X 落在分类带中心。
        Assert.All(layout.Lines, line => Assert.Equal(3, line.Points.Count));
        for (var i = 0; i < layout.Bands.Count; i++)
        {
            Assert.Equal(layout.Bands[i].Center, layout.Lines[0].Points[i].X, 3);
        }

        // 数值大的点的 Y 更小（屏幕坐标向下增长）。
        Assert.True(layout.Lines[0].Points[1].Y < layout.Lines[0].Points[2].Y);
    }

    [Fact]
    public void YTicksStartAtZeroForNonNegativeValues()
    {
        var layout = ChartGeometry.Compute(LineSpec(), 640, 320);

        Assert.Equal(0, layout.MinValue);
        Assert.NotEmpty(layout.YTicks);
        Assert.Equal(0, layout.YTicks[0].Value);
        // 上限要盖住最大值 200。
        Assert.True(layout.MaxValue >= 200);

        // 最高刻度落在绘图区顶部，最低刻度落在底部（容差 3px，浮点累加）。
        Assert.Equal(layout.Plot.Y, layout.YTicks[^1].Y, 3);
        Assert.Equal(layout.Plot.Bottom, layout.YTicks[0].Y, 3);
    }

    [Fact]
    public void NegativeValuesKeepZeroInsidePlot()
    {
        var spec = new ChartSpec(
            "盈亏",
            ChartKind.Bar,
            [new ChartSeries("毛利", [new ChartPoint("一月", -80), new ChartPoint("二月", 150)])]);

        var layout = ChartGeometry.Compute(spec, 400, 240);

        Assert.True(layout.MinValue < 0);
        Assert.True(layout.MaxValue > 0);
        Assert.All(layout.YTicks, tick => Assert.InRange(tick.Y, layout.Plot.Y - 0.5, layout.Plot.Bottom + 0.5));
    }

    [Fact]
    public void BarsStayInsideTheirBandAndSplitBySeries()
    {
        var spec = new ChartSpec(
            "双系列",
            ChartKind.Bar,
            [
                new ChartSeries("A", [new ChartPoint("x", 10), new ChartPoint("y", 20)]),
                new ChartSeries("B", [new ChartPoint("x", 15), new ChartPoint("y", 25)]),
            ]);

        var layout = ChartGeometry.Compute(spec, 480, 260);

        Assert.Equal(4, layout.Bars.Count);
        foreach (var bar in layout.Bars)
        {
            var band = layout.Bands.Single(b => bar.Rect.CenterX >= b.Left - 0.01 && bar.Rect.CenterX <= b.Right + 0.01);
            Assert.InRange(bar.Rect.X, band.Left, band.Right);
            Assert.InRange(bar.Rect.Right, band.Left, band.Right + 0.01);
        }

        // 同一分类带里两个系列的柱子不重叠。
        var xBars = layout.Bars.Where(b => b.Rect.CenterX < layout.Bands[1].Left).OrderBy(b => b.Rect.X).ToList();
        Assert.Equal(2, xBars.Count);
        Assert.True(xBars[0].Rect.Right <= xBars[1].Rect.X + 0.01);
    }

    [Fact]
    public void BarsStartFromZeroEvenWhenValuesAreClose()
    {
        var spec = new ChartSpec(
            "接近的值",
            ChartKind.Bar,
            [new ChartSeries("s", [new ChartPoint("a", 1000), new ChartPoint("b", 1001)])]);

        var layout = ChartGeometry.Compute(spec, 400, 240);

        // 从 0 起：1000 的柱子应撑满大半块绘图区，而不是「两根等高柱」。
        Assert.Equal(0, layout.MinValue);
        var bar = layout.Bars[0];
        Assert.True(bar.Rect.Height > layout.Plot.Height * 0.5);
    }

    [Fact]
    public void PieSlicesSumToFullCircle()
    {
        var spec = new ChartSpec(
            "占比",
            ChartKind.Pie,
            [new ChartSeries("城市", [new ChartPoint("成都", 30), new ChartPoint("杭州", 50), new ChartPoint("上海", 20)])]);

        var layout = ChartGeometry.Compute(spec, 360, 240);

        Assert.Equal(3, layout.Slices.Count);
        Assert.Equal(360, layout.Slices.Sum(s => s.SweepAngle), 6);
        Assert.Equal(0, layout.Slices[0].StartAngle, 6);
        Assert.Equal(50, layout.Slices[1].Percent, 6);

        // 圆心落在画布中心：饼图不吃纵轴留白。
        var (cx, _, _) = ChartGeometry.PieCircle(layout);
        Assert.Equal(layout.Canvas.Width / 2, cx, 3);
    }

    [Fact]
    public void MissingCategoriesDoNotInventPoints()
    {
        var spec = new ChartSpec(
            "稀疏",
            ChartKind.Line,
            [
                new ChartSeries("A", [new ChartPoint("一", 1), new ChartPoint("二", 2), new ChartPoint("三", 3)]),
                new ChartSeries("B", [new ChartPoint("二", 9)]),
            ]);

        var layout = ChartGeometry.Compute(spec, 400, 240);

        Assert.Equal(3, layout.Bands.Count);
        Assert.Equal(3, layout.Lines[0].Points.Count);
        // 只画真有数据的点，不补 0、不插值。
        Assert.Single(layout.Lines[1].Points);
        Assert.Equal(layout.Bands[1].Center, layout.Lines[1].Points[0].X, 3);
    }

    [Fact]
    public void NormalizeDropsEmptySeriesAndCleansNaNAndInfinity()
    {
        var spec = new ChartSpec(
            null,
            ChartKind.Line,
            [
                new ChartSeries("空", []),
                new ChartSeries("脏", [new ChartPoint("a", double.NaN), new ChartPoint("b", double.PositiveInfinity)]),
            ]);

        var normalized = ChartSpec.Normalize(spec);

        Assert.Single(normalized.Series);
        Assert.All(normalized.Series[0].Points, point => Assert.Equal(0, point.Value));
    }

    [Fact]
    public void EmptySpecStillProducesDrawableCanvas()
    {
        var layout = ChartGeometry.Compute(null, 100, 60);

        // 尺寸太小时按最小值兜底，绘图区宽高不能为负。
        Assert.True(layout.Canvas.Width >= 120);
        Assert.True(layout.Plot.Width > 0);
        Assert.True(layout.Plot.Height > 0);
        Assert.Empty(layout.Lines);
        Assert.Empty(layout.Bars);
    }

    [Fact]
    public void NiceStepPicksReadableNumbers()
    {
        Assert.Equal(1, ChartGeometry.NiceStep(0.7));
        Assert.Equal(2, ChartGeometry.NiceStep(1.3));
        Assert.Equal(2.5, ChartGeometry.NiceStep(2.4));
        Assert.Equal(5, ChartGeometry.NiceStep(4));
        Assert.Equal(10, ChartGeometry.NiceStep(9.5));
        Assert.Equal(0.25, ChartGeometry.NiceStep(0.21), 6);
        Assert.Equal(1, ChartGeometry.NiceStep(0));
    }

    [Fact]
    public void SvgContainsSeriesColorsAndAxisLabels()
    {
        var svg = ChartSvg.Render(LineSpec(), 640, 320, ChartPalette.Light, "#1F2328", "#FFFFFF");

        Assert.StartsWith("<svg", svg);
        Assert.EndsWith("</svg>", svg);
        Assert.Contains(ChartPalette.Light[0], svg);
        Assert.Contains("一月", svg);
        Assert.Contains("订单金额", svg);
        // 折线是 path，不是 polyline：两个前端都按 path 的 d 理解。
        Assert.Contains("stroke-linejoin=\"round\"", svg);
    }

    [Fact]
    public void SvgEscapesTitlesWithMarkupCharacters()
    {
        var spec = new ChartSpec("a<b & c", ChartKind.Pie, [new ChartSeries("s", [new ChartPoint("x", 1)])]);

        var svg = ChartSvg.Render(spec, 300, 200, ChartPalette.Light, "#000000", "#FFFFFF");

        Assert.DoesNotContain("a<b", svg);
        Assert.Contains("a&lt;b &amp; c", svg);
    }

    [Fact]
    public void SvgRendersEmptyStateInsteadOfBrokenAxes()
    {
        var svg = ChartSvg.Render(null, 300, 200, ChartPalette.Light, "#000000", "#FFFFFF");

        Assert.Contains("没有可绘制的数据", svg);
        Assert.DoesNotContain("<path", svg);
    }

    [Fact]
    public void SingleCategoryPieDrawsCircleNotArc()
    {
        var spec = new ChartSpec(
            null,
            ChartKind.Pie,
            [new ChartSeries("s", [new ChartPoint("全部", 42)])]);

        var svg = ChartSvg.Render(spec, 300, 200, ChartPalette.Light, "#000000", "#FFFFFF");

        // 100% 的扇形用 <circle>：SVG 圆弧命令画不出起点终点重合的整圆。
        Assert.Contains("<circle", svg);
        Assert.DoesNotContain("<path", svg);
    }

    [Fact]
    public void AreaLayoutClosesToZeroBaseline()
    {
        var spec = new ChartSpec(
            "累积",
            ChartKind.Area,
            [new ChartSeries("华东", [new ChartPoint("一月", 120), new ChartPoint("二月", 180)])]);

        var layout = ChartGeometry.Compute(spec, 480, 260);

        // 面积图既要有线（描边）也要有填充块，且基线就是零线（非负数据从 0 起）。
        Assert.Single(layout.Lines);
        var area = Assert.Single(layout.Areas);
        Assert.Equal(2, area.Points.Count);
        Assert.Equal(layout.Plot.Bottom, area.BaselineY, 3);
    }

    [Fact]
    public void AreaBaselineStaysInsidePlotWhenAllValuesAreNegative()
    {
        var spec = new ChartSpec(
            "亏损",
            ChartKind.Area,
            [new ChartSeries("毛利", [new ChartPoint("一月", -80), new ChartPoint("二月", -20)])]);

        var layout = ChartGeometry.Compute(spec, 480, 260);

        // 全负时零线在绘图区上方：基线必须夹在绘图区里，否则填充会画到标题区去。
        var area = Assert.Single(layout.Areas);
        Assert.Equal(layout.Plot.Y, area.BaselineY, 3);
        Assert.All(area.Points, point => Assert.InRange(point.Y, layout.Plot.Y - 0.5, layout.Plot.Bottom + 0.5));
    }

    [Fact]
    public void ScatterLayoutHasPointsButNoConnectingLine()
    {
        var spec = new ChartSpec(
            "两次测量",
            ChartKind.Scatter,
            [new ChartSeries("A", [new ChartPoint("一", 3), new ChartPoint("二", 9)])]);

        var layout = ChartGeometry.Compute(spec, 480, 260);

        // 散点不连线：有 marker、没有 line。
        Assert.Empty(layout.Lines);
        Assert.Equal(2, layout.Markers.Count);
        Assert.All(layout.Markers, marker => Assert.Equal(layout.Bands[marker.Label == "一" ? 0 : 1].Center, marker.X, 3));
    }

    [Fact]
    public void BarMarkersSitOnBarTopCenter()
    {
        var spec = new ChartSpec(
            "柱",
            ChartKind.Bar,
            [new ChartSeries("A", [new ChartPoint("x", 10), new ChartPoint("y", 20)])]);

        var layout = ChartGeometry.Compute(spec, 480, 260);

        Assert.Equal(2, layout.Bars.Count);
        Assert.All(layout.Bars, bar =>
        {
            Assert.NotNull(bar.Marker);
            Assert.Equal(bar.Rect.CenterX, bar.Marker!.X, 3);
            Assert.Equal(bar.Rect.Y, bar.Marker.Y, 3);
            Assert.Equal(bar.SeriesIndex, bar.Marker.SeriesIndex);
        });
    }

    [Fact]
    public void HitTestPicksNearestMarkerWithinToleranceAndIgnoresFarOnes()
    {
        var layout = ChartGeometry.Compute(LineSpec(), 640, 320);
        var target = layout.Markers[1];

        Assert.Equal(target, ChartGeometry.HitTest(layout, target.X + 2, target.Y - 3));
        // 离所有点都远（绘图区右下角空白处）不该命中。
        Assert.Null(ChartGeometry.HitTest(layout, layout.Plot.Right - 1, layout.Plot.Bottom - 1, tolerance: 4));
        // 空布局不抛。
        var empty = ChartGeometry.Compute(null, 200, 120);
        Assert.Null(ChartGeometry.HitTest(empty, 10, 10));
    }

    [Fact]
    public void AreaSvgFillsPolygonAndCarriesHoverTitles()
    {
        var spec = new ChartSpec(
            "累积",
            ChartKind.Area,
            [new ChartSeries("华东", [new ChartPoint("一月", 120), new ChartPoint("二月", 180)])]);

        var svg = ChartSvg.Render(spec, 480, 260, ChartPalette.Light, "#1F2328", "#FFFFFF");

        // 填充块 + 描边各自一条 path；填充透明度写死在 SVG 里，不靠 CSS 类名（WebView 里没有样式表）。
        Assert.Contains("fill-opacity=\"0.18\"", svg);
        // 中间点会被 HtmlEncode 转成数字实体（U+00B7 → &#183;），浏览器照常显示「·」。
        Assert.Contains("<title>华东 &#183; 一月：120</title>", svg);
    }

    [Fact]
    public void ScatterSvgDrawsPointsWithoutStrokePath()
    {
        var spec = new ChartSpec(
            "两次测量",
            ChartKind.Scatter,
            [new ChartSeries("A", [new ChartPoint("一", 3), new ChartPoint("二", 9)])]);

        var svg = ChartSvg.Render(spec, 480, 260, ChartPalette.Light, "#1F2328", "#FFFFFF");

        // 散点：只有圆点（实心，r=3.6），没有连线 path。
        Assert.Contains("r=\"3.6\"", svg);
        Assert.DoesNotContain("stroke-linejoin=\"round\"", svg);
        Assert.Contains("<title>A &#183; 一：3</title>", svg);
    }

    // ------------------------------------------------------------------ 雷达 / 漏斗

    private static double Distance(ChartRect plot, ChartPointPlot point) =>
        Math.Sqrt(Math.Pow(point.X - plot.CenterX, 2) + Math.Pow(point.Y - plot.CenterY, 2));

    private static ChartSpec RadarSpec() => new(
        "团队能力",
        ChartKind.Radar,
        [
            new ChartSeries("后端",
            [
                new ChartPoint("可读性", 40), new ChartPoint("性能", 80), new ChartPoint("测试", 60),
                new ChartPoint("文档", 20), new ChartPoint("复用", 50),
            ]),
        ]);

    private static ChartSpec FunnelSpec() => new(
        "转化",
        ChartKind.Funnel,
        [
            new ChartSeries("人数",
            [
                new ChartPoint("点击", 640), new ChartPoint("曝光", 1200), new ChartPoint("支付", 80),
                new ChartPoint("流失", -5),
            ]),
        ]);

    [Fact]
    public void RadarLayoutSpreadsAxesEvenlyFromTwelveOClock()
    {
        var layout = ChartGeometry.Compute(RadarSpec(), 480, 320);

        Assert.Equal(5, layout.RadarAxes.Count);
        // 0 度在正上方、顺时针等分：5 条轴间隔 72 度。
        Assert.Equal(0, layout.RadarAxes[0].Angle, 3);
        Assert.Equal(72, layout.RadarAxes[1].Angle, 3);

        var shape = Assert.Single(layout.RadarShapes);
        Assert.Equal(layout.RadarAxes.Count, shape.Points.Count);

        // 第一根轴在正上方：X 与圆心齐平、Y 在圆心之上。
        Assert.Equal(layout.Plot.CenterX, shape.Points[0].X, 3);
        Assert.True(shape.Points[0].Y < layout.Plot.CenterY);

        // 上限取整到刻度步长：80 正好落在外环上，最大值顶点因此就是外环的顶点。
        Assert.Equal(80, layout.RadarRings[^1].Value, 3);
        Assert.Equal(layout.RadarRings[^1].Radius, Distance(layout.Plot, shape.Points[1]), 3);
    }

    [Fact]
    public void RadarTreatsNegativeValuesAsZeroRadius()
    {
        var spec = new ChartSpec(
            "带负值",
            ChartKind.Radar,
            [new ChartSeries("A", [new ChartPoint("a", 50), new ChartPoint("b", -10), new ChartPoint("c", 100)])]);

        var layout = ChartGeometry.Compute(spec, 480, 320);
        var shape = Assert.Single(layout.RadarShapes);

        // 负值按 0 处理 → 顶点落在圆心；取绝对值会把「亏损」画成「盈余」。
        Assert.Equal(layout.Plot.CenterX, shape.Points[1].X, 3);
        Assert.Equal(layout.Plot.CenterY, shape.Points[1].Y, 3);
        Assert.Equal(layout.RadarRings[^1].Radius, Distance(layout.Plot, shape.Points[2]), 3);
    }

    [Fact]
    public void RadarWithTwoCategoriesShowsHintInsteadOfDrawableShape()
    {
        var spec = new ChartSpec(
            "两面",
            ChartKind.Radar,
            [new ChartSeries("A", [new ChartPoint("x", 1), new ChartPoint("y", 2)])]);

        var layout = ChartGeometry.Compute(spec, 400, 300);

        // 两条轴围不出多边形：宁可不画，也不画成一条折返的线被读成趋势图。
        Assert.Empty(layout.RadarAxes);
        Assert.Empty(layout.RadarShapes);

        var svg = ChartSvg.Render(spec, 400, 300, ChartPalette.Light, "#1F2328", "#FFFFFF");
        Assert.Contains(ChartSvg.RadarHint, svg);
    }

    [Fact]
    public void FunnelLayoutSortsDescendingAndTapersEveryStep()
    {
        var layout = ChartGeometry.Compute(FunnelSpec(), 480, 320);

        Assert.Equal(4, layout.FunnelSteps.Count);
        // 输入顺序是「点击 → 曝光 → 支付」，输出按数值降序：漏斗读的是逐级收窄，不是录入顺序。
        Assert.Equal(
            new[] { "曝光", "点击", "支付", "流失" },
            layout.FunnelSteps.Select(step => step.Label));

        foreach (var step in layout.FunnelSteps)
        {
            var topWidth = step.Points[1].X - step.Points[0].X;
            var bottomWidth = step.Points[2].X - step.Points[3].X;
            // 每段都上宽下窄，但最后一段收成 35%，不收成尖角（尖角读不出「还剩多少」）。
            Assert.True(topWidth >= bottomWidth, $"{step.Label}: {topWidth} < {bottomWidth}");
            Assert.True(bottomWidth > 0);
        }

        // 负值阶段按 0 处理：宽度退到最小值，占比 0。
        Assert.Equal(0, layout.FunnelSteps[^1].Value, 3);
        Assert.Equal(0, layout.FunnelSteps[^1].Percent, 3);
        Assert.Equal(100, layout.FunnelSteps.Sum(step => step.Percent), 3);

        // 段自上而下排列，且每段中心有 marker（悬浮观感与其它图形一致）。
        Assert.True(layout.FunnelSteps[1].Points[0].Y > layout.FunnelSteps[0].Points[0].Y);
        Assert.Equal(layout.FunnelSteps.Count, layout.Markers.Count);
    }

    [Fact]
    public void FunnelSvgDrawsTrapezoidsWithInlineLabelsAndLegendPercent()
    {
        // 背景刻意给深色：段内文字固定白字，只有背景不是白色时 "fill=\"#FFFFFF\"" 才能证明是标签而不是底色。
        var svg = ChartSvg.Render(FunnelSpec(), 480, 320, ChartPalette.Light, "#EEEEEE", "#111111");

        Assert.Contains("fill=\"#FFFFFF\"", svg);
        Assert.Contains("曝光", svg);
        // 图例带占比：1200 / (1200+640+80) = 62.5%。
        Assert.Contains("曝光 62.5%", svg);
    }

    [Fact]
    public void RadarSvgDrawsRingGridAndAxisTitles()
    {
        var svg = ChartSvg.Render(RadarSpec(), 480, 320, ChartPalette.Light, "#1F2328", "#FFFFFF");

        // 环 + 轴都用低透明度线，多边形用系列色。
        Assert.Contains("stroke-opacity=\"0.16\"", svg);
        Assert.Contains("fill-opacity=\"0.14\"", svg);
        Assert.Contains("可读性", svg);
        // 顶点带 <title>：雷达图的悬浮提示与折线图同一套。
        Assert.Contains("<title>后端 &#183; 性能：80</title>", svg);
    }

    // ------------------------------------------------------------------ 双轴

    /// <summary>双轴：收入（2000/4000，万元）与毛利率（0.2/0.4，比例）量纲差四个数量级。</summary>
    private static ChartSpec DualAxisSpec() => new(
        "收入与毛利率",
        ChartKind.Line,
        [
            new ChartSeries("收入", [new ChartPoint("一月", 2000), new ChartPoint("二月", 4000)]),
            new ChartSeries("毛利率", [new ChartPoint("一月", 0.2), new ChartPoint("二月", 0.4)], Axis: 1),
        ]);

    [Fact]
    public void SecondaryAxisGetsItsOwnTicksAndRightPadding()
    {
        var layout = ChartGeometry.Compute(DualAxisSpec(), 640, 320);

        Assert.True(layout.HasSecondaryAxis);
        Assert.NotEmpty(layout.YTicksRight);
        // 两根轴各按自己的数据取范围：互不干扰正是双轴的意义。
        Assert.True(layout.MaxValue >= 4000);
        Assert.True(layout.RightMaxValue < 1);
        // 右侧要留出刻度位置，否则最右那一位数字被画布裁掉。
        Assert.True(layout.Plot.Right <= layout.Canvas.Width - ChartGeometry.PaddingLeft + 0.001);
    }

    [Fact]
    public void SecondarySeriesMapsOntoRightAxisScale()
    {
        var layout = ChartGeometry.Compute(DualAxisSpec(), 640, 320);
        var secondary = layout.Lines.Single(line => line.SeriesIndex == 1);

        // 次轴最大值 0.4 落在绘图区顶部附近；若误用主轴范围（0…4000），0.4 会紧贴底边
        // —— 这正是「不做双轴」时毛利率那条线变成一条贴底直线的样子。
        Assert.True(secondary.Points[1].Y < layout.Plot.CenterY);

        var marker = Assert.Single(layout.Markers, item => item.SeriesIndex == 1 && item.Label == "二月");
        Assert.True(marker.Secondary);
        // 主轴的点不带次轴标记，否则提示会给左轴的值也标上「（右轴）」。
        Assert.All(layout.Markers.Where(item => item.SeriesIndex == 0), item => Assert.False(item.Secondary));
    }

    [Fact]
    public void SingleAxisChartHasNoRightTicks()
    {
        var layout = ChartGeometry.Compute(LineSpec(), 640, 320);

        Assert.False(layout.HasSecondaryAxis);
        Assert.Empty(layout.YTicksRight);
    }

    [Fact]
    public void NormalizeKeepsAxisAndRescuesAllSecondarySeries()
    {
        // Normalize 是唯一的数据清洗入口：漏带 Axis 就会让双轴图静默退化成单轴。
        Assert.Equal(1, ChartSpec.Normalize(DualAxisSpec()).Series[1].Axis);

        // 全在次轴 = 没有主轴：第一条挪回左轴，否则左侧只剩一条 0…1 的无意义刻度。
        var allSecondary = ChartSpec.Normalize(new ChartSpec(
            null,
            ChartKind.Line,
            [
                new ChartSeries("A", [new ChartPoint("一", 1)], Axis: 1),
                new ChartSeries("B", [new ChartPoint("一", 2)], Axis: 1),
            ]));

        Assert.Equal(0, allSecondary.Series[0].Axis);
        Assert.Equal(1, allSecondary.Series[1].Axis);
    }

    [Fact]
    public void DualAxisSvgDrawsRightTicksAndMarksSecondarySeries()
    {
        var svg = ChartSvg.Render(DualAxisSpec(), 640, 320, ChartPalette.Light, "#1F2328", "#FFFFFF");

        // 右轴刻度靠绘图区右侧左对齐；图例与悬浮提示都标出「右轴」。
        Assert.Contains("text-anchor=\"start\"", svg);
        Assert.Contains("毛利率（右轴）", svg);
        Assert.Contains("毛利率（右轴） &#183; 二月：0.4", svg);
    }
}
