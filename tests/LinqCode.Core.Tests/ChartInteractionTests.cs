using LinqCode.Core.Charts;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 图表交互：图例排布、命中、隐藏后的重算、以及缩放的夹取。
/// </summary>
/// <remarks>
/// 这些断言全部落在「几何数字」上，不看像素：交互出错的典型表现是
/// 「点在图例上但判定没命中」和「藏了一条线但刻度没变」，两者都能用坐标与范围直接钉住。
/// </remarks>
public sealed class ChartInteractionTests
{
    private static ChartSpec LineSpec(int seriesCount = 2) => new(
        "趋势",
        ChartKind.Line,
        Enumerable.Range(0, seriesCount)
            .Select(i => new ChartSeries(
                "S" + i,
                [new ChartPoint("一月", 10 * (i + 1)), new ChartPoint("二月", 20 * (i + 1))]))
            .ToArray());

    [Fact]
    public void LegendIsLaidOutInsideTheCanvasAndAboveTheBottomEdge()
    {
        var layout = ChartGeometry.Compute(LineSpec(3), 480, 260);

        Assert.Equal(3, layout.LegendItems.Count);
        Assert.All(layout.LegendItems, item =>
        {
            Assert.InRange(item.Rect.X, 0, layout.Canvas.Width);
            Assert.InRange(item.Rect.Right, 0, layout.Canvas.Width);
            Assert.InRange(item.Rect.Bottom, 0, layout.Canvas.Height);
        });
    }

    [Fact]
    public void LegendTakesItsBandOutOfThePlot()
    {
        var withLegend = ChartGeometry.Compute(LineSpec(3), 480, 260);

        // 图例带从绘图区扣掉：绘图区底边必须在图例顶边之上，否则图例会压住横轴标签甚至数据。
        var legendTop = withLegend.LegendItems.Min(item => item.Rect.Y);
        Assert.True(
            withLegend.Plot.Bottom <= legendTop,
            $"绘图区底 {withLegend.Plot.Bottom:0.#} 不该越过图例顶 {legendTop:0.#}");
    }

    [Fact]
    public void FunnelLegendSitsBelowTheLastStep()
    {
        // 漏斗段是从上往下铺满绘图区的：图例不扣高度就会盖住最后一段（这也是最初的问题）。
        var spec = new ChartSpec(
            "转化",
            ChartKind.Funnel,
            [new ChartSeries("步骤", [new ChartPoint("曝光", 12000), new ChartPoint("点击", 6400)])]);

        var layout = ChartGeometry.Compute(spec, 720, 260);

        var lastStepBottom = layout.FunnelSteps.Max(step => step.Points[3].Y);
        var legendTop = layout.LegendItems.Min(item => item.Rect.Y);
        Assert.True(
            legendTop >= lastStepBottom,
            $"图例顶 {legendTop:0.#} 压在漏斗段（底 {lastStepBottom:0.#}）上了");
    }

    [Fact]
    public void ClickingTheLegendHidesThatSeriesAndClickingAgainShowsIt()
    {
        var spec = LineSpec(2);
        var layout = ChartGeometry.Compute(spec, 480, 260);
        var item = layout.LegendItems[1];

        var hit = ChartInteraction.HitLegend(layout, item.Rect.CenterX, item.Rect.CenterY);
        Assert.NotNull(hit);
        Assert.Equal(1, hit!.SeriesIndex);

        var hidden = ChartInteraction.ToggleLegend(ChartViewState.Default, hit);
        Assert.Contains(1, hidden.HiddenSeries);

        var shown = ChartInteraction.ToggleLegend(hidden, hit);
        Assert.DoesNotContain(1, shown.HiddenSeries);
    }

    [Fact]
    public void HidingASeriesRemovesItsDataButKeepsItsLegendEntry()
    {
        var spec = LineSpec(2);
        var layout = ChartGeometry.Compute(spec, 480, 260);
        var hidden = ChartInteraction.Toggle(ChartViewState.Default, 1);

        var after = ChartGeometry.Compute(spec, 480, 260, hidden);

        // 数据里没有 S1 的任何点了（用系列名判定，SeriesIndex 仍保留原值以免颜色错位）。
        Assert.DoesNotContain(after.Markers, marker => marker.SeriesName == "S1");
        Assert.Contains(after.Markers, marker => marker.SeriesName == "S0");

        // 图例项必须还在：否则用户再也点不回来，那条线就"永久消失"了。
        Assert.Equal(2, after.LegendItems.Count);
        Assert.True(after.LegendItems.Single(item => item.SeriesIndex == 1).Hidden);
    }

    [Fact]
    public void HidingALargeSeriesShrinksTheValueRange()
    {
        var spec = new ChartSpec(
            "量级",
            ChartKind.Line,
            [
                new ChartSeries("小", [new ChartPoint("a", 10)]),
                new ChartSeries("大", [new ChartPoint("a", 1000)]),
            ]);

        var all = ChartGeometry.Compute(spec, 480, 260);
        var onlySmall = ChartGeometry.Compute(spec, 480, 260, ChartInteraction.Toggle(ChartViewState.Default, 1));

        Assert.Equal(1000, all.MaxValue);
        Assert.True(
            onlySmall.MaxValue <= 20,
            $"藏掉大值系列后纵轴应跟着收窄，实际上限 {onlySmall.MaxValue}");
    }

    [Fact]
    public void HidingTheOnlySecondarySeriesAlsoDropsTheRightAxis()
    {
        var spec = new ChartSpec(
            "双轴",
            ChartKind.Line,
            [
                new ChartSeries("收入", [new ChartPoint("一月", 100)]),
                new ChartSeries("毛利率", [new ChartPoint("一月", 0.3)], Axis: 1),
            ]);

        var before = ChartGeometry.Compute(spec, 480, 260);
        Assert.True(before.HasSecondaryAxis);

        var after = ChartGeometry.Compute(spec, 480, 260, ChartInteraction.Toggle(ChartViewState.Default, 1));

        // 右侧刻度必须一起消失：留一根没有任何线在读的轴，读者会去找那条线。
        Assert.False(after.HasSecondaryAxis);
        Assert.Empty(after.YTicksRight);
    }

    [Fact]
    public void PieRecomputesPercentagesFromTheVisibleSlices()
    {
        var spec = new ChartSpec(
            "占比",
            ChartKind.Pie,
            [new ChartSeries("城市", [new ChartPoint("成都", 50), new ChartPoint("杭州", 30), new ChartPoint("上海", 20)])]);

        var after = ChartGeometry.Compute(spec, 480, 260, ChartInteraction.Toggle(ChartViewState.Default, 2));

        Assert.Equal(2, after.Slices.Count);
        Assert.Equal(100, after.Slices.Sum(slice => slice.Percent), 3);
        // 上海被藏起来了，图例里仍要有它（并且标成 Hidden），否则点不回来。
        Assert.Equal(3, after.LegendItems.Count);
        Assert.True(after.LegendItems.Single(item => item.SeriesIndex == 2).Hidden);
    }

    [Fact]
    public void FunnelKeepsOriginalIndexesAfterHidingAStep()
    {
        var spec = new ChartSpec(
            "转化",
            ChartKind.Funnel,
            [new ChartSeries(
                "步骤",
                [
                    new ChartPoint("曝光", 12000),
                    new ChartPoint("点击", 6400),
                    new ChartPoint("加购", 2600),
                    new ChartPoint("下单", 1150),
                ])]);

        var after = ChartGeometry.Compute(spec, 480, 260, ChartInteraction.Toggle(ChartViewState.Default, 1));

        // 段号保留原位置（0/2/3）：重排会让"加购"从 2 号色变成 1 号色，看起来像换了一条数据。
        Assert.Equal(new[] { 0, 2, 3 }, after.FunnelSteps.Select(step => step.Index).ToArray());
    }

    [Fact]
    public void ZoomKeepsPointsInsideThePlot()
    {
        var spec = LineSpec(1);
        var layout = ChartGeometry.Compute(spec, 480, 260);
        var zoomed = ChartInteraction.Zoom(ChartViewState.Default, 4, 0.5);
        var after = ChartGeometry.Compute(spec, 480, 260, zoomed);

        Assert.All(after.Markers, marker =>
            Assert.InRange(marker.Y, after.Plot.Y - 0.01, after.Plot.Bottom + 0.01));
    }

    [Fact]
    public void ZoomIsClampedAndResetsTheAnchor()
    {
        var once = ChartInteraction.Zoom(ChartViewState.Default, 1.15, 0.9);
        Assert.Equal(1.15, once.Zoom, 3);
        Assert.Equal(0.9, once.Anchor, 3);

        var tooFar = ChartInteraction.Zoom(once, 1000, 0.9);
        Assert.Equal(ChartInteraction.MaxZoom, tooFar.Zoom, 3);

        var back = ChartInteraction.Zoom(tooFar, 0.0001, 0.9);
        Assert.Equal(ChartInteraction.MinZoom, back.Zoom, 3);
        // 缩回原尺寸时锚点一并复位：否则下一次放大还会偏在上一次的位置。
        Assert.Equal(0.5, back.Anchor, 3);
    }

    [Fact]
    public void WheelFactorIsOneStepFifteenPercent()
    {
        Assert.Equal(1.15, ChartInteraction.FactorFor(1), 3);
        Assert.Equal(1, ChartInteraction.FactorFor(0), 3);
        Assert.True(ChartInteraction.FactorFor(-1) < 1);
    }

    [Fact]
    public void AnchorMapsPlotBottomToZero()
    {
        var layout = ChartGeometry.Compute(LineSpec(1), 480, 260);
        Assert.Equal(0, ChartInteraction.AnchorAt(layout, layout.Plot.Bottom), 3);
        Assert.Equal(1, ChartInteraction.AnchorAt(layout, layout.Plot.Y), 3);
        Assert.Equal(0.5, ChartInteraction.AnchorAt(layout, layout.Plot.CenterY), 3);
    }

    [Fact]
    public void EmptySpecHasNoLegend()
    {
        var layout = ChartGeometry.Compute(new ChartSpec(null, ChartKind.Line, []), 480, 260);
        Assert.Empty(layout.LegendItems);
    }
}
