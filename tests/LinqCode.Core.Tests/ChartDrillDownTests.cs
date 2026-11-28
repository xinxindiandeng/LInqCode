using LinqCode.Core.Charts;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 图表下钻：点中哪个点、往编辑器里插什么、怎么转义。
/// </summary>
/// <remarks>
/// 下钻最容易「看起来成功」：点了没反应与点了但插了空串，在截图里一模一样。
/// 所以这里全部断言具体字符串：分类要带引号、数值不能有千分位、汉字不能被转成 <c>\uXXXX</c>。
/// </remarks>
public sealed class ChartDrillDownTests
{
    private static ChartSpec LineSpec() => new(
        "趋势",
        ChartKind.Line,
        [
            new ChartSeries("杭州", [new ChartPoint("一月", 12.5), new ChartPoint("二月", -3)]),
            new ChartSeries("上海", [new ChartPoint("一月", 30), new ChartPoint("二月", 40)]),
        ]);

    private static ChartSpec PieSpec() => new(
        "占比",
        ChartKind.Pie,
        [new ChartSeries("份额", [new ChartPoint("直接访问", 60), new ChartPoint("自然搜索", 40)])]);

    [Fact]
    public void HitPointReturnsTheMarkerUnderTheCursor()
    {
        var layout = ChartGeometry.Compute(LineSpec(), 480, 260);
        var marker = layout.Markers.First(m => m.Label == "二月" && m.SeriesName == "上海");

        var hit = ChartDrillDown.HitPoint(layout, marker.X, marker.Y);

        Assert.NotNull(hit);
        Assert.Equal("上海", hit!.SeriesName);
        Assert.Equal("二月", hit.Label);
        Assert.Equal(40, hit.Value);
    }

    [Fact]
    public void HitPointMissesTheEmptyMiddleOfThePlot()
    {
        var layout = ChartGeometry.Compute(LineSpec(), 480, 260);

        // 绘图区正中通常离所有点都远：这里必须返回 null，否则「点空白也插文本」会让人不敢碰图。
        Assert.Null(ChartDrillDown.HitPoint(layout, layout.Plot.CenterX, layout.Plot.Y + 2));
    }

    [Fact]
    public void PieSliceIsDrillableAnywhereInsideIt()
    {
        var layout = ChartGeometry.Compute(PieSpec(), 480, 300);
        var (centerX, centerY, radius) = ChartGeometry.PieCircle(layout);

        // 角度约定：0 度在 12 点、顺时针为正。60% 的「直接访问」铺满 0–216 度，
        // 「自然搜索」占 216–360 度 —— 所以 100 度落第一块、300 度落第二块。
        static (double X, double Y) At(double centerX, double centerY, double radius, double degrees)
        {
            var radians = degrees * Math.PI / 180;
            return (centerX + (Math.Sin(radians) * radius * 0.5), centerY - (Math.Cos(radians) * radius * 0.5));
        }

        var first = At(centerX, centerY, radius, 100);
        var second = At(centerX, centerY, radius, 300);

        var hitFirst = ChartDrillDown.HitPoint(layout, first.X, first.Y);
        var hitSecond = ChartDrillDown.HitPoint(layout, second.X, second.Y);

        Assert.NotNull(hitFirst);
        Assert.Equal("直接访问", hitFirst!.Label);
        Assert.NotNull(hitSecond);
        Assert.Equal("自然搜索", hitSecond!.Label);

        // 圆外不算命中。
        Assert.Null(ChartDrillDown.HitPoint(layout, centerX + radius + 20, centerY));
    }

    [Fact]
    public void HiddenSeriesHasNoPointToDrillInto()
    {
        var spec = LineSpec();
        var hidden = new HashSet<int> { 1 };
        var layout = ChartGeometry.Compute(spec, 480, 260, new ChartViewState { HiddenSeries = hidden });

        Assert.All(layout.Markers, marker => Assert.NotEqual("上海", marker.SeriesName));
        Assert.DoesNotContain(layout.Markers, marker => marker.SeriesName == "上海");
    }

    [Fact]
    public void HitPointUsesTheZoomedGeometryNotTheOriginalOne()
    {
        var spec = LineSpec();
        var plain = ChartGeometry.Compute(spec, 480, 260);
        var zoomed = ChartGeometry.Compute(spec, 480, 260, new ChartViewState { Zoom = 2, Anchor = 1 });
        var plainMarker = plain.Markers.First(m => m.SeriesName == "杭州" && m.Label == "一月");
        var zoomedMarker = zoomed.Markers.First(m => m.SeriesName == "杭州" && m.Label == "一月");

        // 放大后几何必须真的变了，否则这条断言验不到「用的是放大后的布局」。
        Assert.NotEqual(plainMarker.Y, zoomedMarker.Y);

        // 按放大后的坐标点：带走的是那个点；而不是按上一帧的坐标误带别的分类。
        var hit = ChartDrillDown.HitPoint(zoomed, zoomedMarker.X, zoomedMarker.Y);
        Assert.NotNull(hit);
        Assert.Equal("杭州", hit!.SeriesName);
        Assert.Equal("一月", hit.Label);
        Assert.Equal(12.5, hit.Value);
    }

    [Fact]
    public void LabelIsInsertedAsAStringLiteral()
    {
        var marker = new ChartMarker(0, "杭州", "一月", 12.5, 0, 0);

        Assert.Equal("\"一月\"", ChartDrillDown.InsertText(marker, ChartInsertKind.Label));
    }

    [Fact]
    public void ValueIsInsertedWithoutThousandsSeparator()
    {
        var marker = new ChartMarker(0, "杭州", "一月", 1234.5, 0, 0);

        // 与纵轴/悬浮同口径：两位小数、无千分位。带逗号粘进代码会变成两个实参。
        Assert.Equal("1234.5", ChartDrillDown.InsertText(marker, ChartInsertKind.Value));
    }

    [Fact]
    public void EmptyLabelFallsBackToTheValue()
    {
        // 散点之类没有分类名：点了什么都不带会让人以为坏了，退成数值至少能核对。
        var marker = new ChartMarker(0, "S", string.Empty, 7.25, 0, 0);

        Assert.Equal("7.25", ChartDrillDown.InsertText(marker, ChartInsertKind.Label));
    }

    [Theory]
    [InlineData("三月", "\"三月\"")]
    [InlineData("a\"b", "\"a\\\"b\"")]
    [InlineData("a\\b", "\"a\\\\b\"")]
    [InlineData("a\nb", "\"a\\nb\"")]
    [InlineData("", "\"\"")]
    public void LiteralEscapesOnlyWhatWouldBreakTheLiteral(string label, string expected)
    {
        Assert.Equal(expected, ChartDrillDown.Literal(label));
    }

    [Fact]
    public void LiteralKeepsChineseReadable()
    {
        // 源码是 UTF-8：转成 \u4e09\u6708 只会让脚本更难读，画面上看不出区别但没人愿意维护。
        Assert.DoesNotContain("\\u", ChartDrillDown.Literal("季度汇总（万元）"), StringComparison.Ordinal);
    }

    [Fact]
    public void DescriptionMatchesTheHoverTooltip()
    {
        var marker = new ChartMarker(1, "营收", "三月", 42, 0, 0) { Secondary = true };

        // 一处措辞：悬浮卡、SVG <title>、状态栏必须是同一句，否则用户会以为下钻带错了点。
        Assert.Equal(ChartPainter.MarkerTooltip(marker), ChartDrillDown.Describe(marker));
        Assert.Contains("（右轴）", ChartDrillDown.Describe(marker), StringComparison.Ordinal);
    }
}
