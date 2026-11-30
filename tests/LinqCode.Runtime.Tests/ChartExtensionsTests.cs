using LINQPad;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 脚本侧 <c>Chart()</c> 的行为契约：发出什么块、怎么合并重复分类、标题落在哪里。
/// </summary>
/// <remarks>
/// 用 <see cref="ResultsWriter"/> 的捕获回调断言，不启动查询会话：
/// 这一层只该关心「数据长什么样」，编译/执行链路由 <c>CompilationExecutionTests</c> 管。
/// </remarks>
public sealed class ChartExtensionsTests
{
    private static List<ResultChunk> Capture(Action<ResultsWriter> action)
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("query-1", chunks.Add);
        var previous = ResultsWriter.Current;
        ResultsWriter.Current = writer;
        try
        {
            action(writer);
        }
        finally
        {
            ResultsWriter.Current = previous;
        }

        return chunks;
    }

    [Fact]
    public void ChartEmitsSingleChartChunk()
    {
        var orders = new[] { ("成都", 10d), ("杭州", 20d) };

        var chunks = Capture(_ => orders.Chart(o => o.Item1, o => o.Item2, "城市金额", ChartKind.Bar));

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Chart, chunk.Kind);
        Assert.Equal("城市金额", chunk.Title);
        Assert.NotNull(chunk.Chart);
        Assert.Equal(ChartKind.Bar, chunk.Chart!.Kind);
        Assert.Equal(["成都", "杭州"], chunk.Chart.Categories);
    }

    [Theory]
    [InlineData(ChartKind.Area)]
    [InlineData(ChartKind.Scatter)]
    [InlineData(ChartKind.Radar)]
    [InlineData(ChartKind.Funnel)]
    public void NewChartKindsSurviveTheChunk(ChartKind kind)
    {
        // 面积/散点/雷达/漏斗都是「布局端新加的分支」，脚本侧不能把它们悄悄退化成折线：
        // 这类退化在界面上只表现为「图长得不太对」，没人会报 bug。
        var orders = new[] { ("周一", 320d), ("周二", 480d) };

        var chunks = Capture(_ => orders.Chart(o => o.Item1, o => o.Item2, "访问量", kind));

        Assert.Equal(kind, Assert.Single(chunks).Chart!.Kind);
    }

    [Fact]
    public void DuplicateCategoriesAreSummedInFirstSeenOrder()
    {
        var orders = new[]
        {
            ("成都", 10d), ("杭州", 5d), ("成都", 30d), ("上海", 7d), ("杭州", 1d),
        };

        var chunks = Capture(_ => orders.Chart(o => o.Item1, o => o.Item2, kind: ChartKind.Bar));

        var spec = chunks.Single().Chart!;
        var series = spec.Series.Single();
        Assert.Equal(["成都", "杭州", "上海"], spec.Categories);
        Assert.Equal(40, series.Points[0].Value);
        Assert.Equal(6, series.Points[1].Value);
        Assert.Equal(7, series.Points[2].Value);
    }

    [Fact]
    public void GroupSelectorProducesOneSeriesPerGroupInSourceOrder()
    {
        var rows = new[]
        {
            ("一月", "成都", 1d), ("一月", "杭州", 2d), ("二月", "杭州", 3d),
        };

        var chunks = Capture(_ => rows.Chart(r => r.Item1, r => r.Item3, r => r.Item2, "按月"));

        var spec = chunks.Single().Chart!;
        Assert.Equal(["成都", "杭州"], spec.Series.Select(s => s.Name));
        // 每个系列只包含自己那些分类：成都只有一个月，杭州有两个月。
        Assert.Single(spec.Series[0].Points);
        Assert.Equal(2, spec.Series[1].Points.Count);
    }

    [Fact]
    public void NumericSequenceUsesOneBasedIndexLabels()
    {
        var chunks = Capture(_ => new[] { 1d, 4d, 9d }.Chart("平方"));

        var spec = chunks.Single().Chart!;
        Assert.Equal(["1", "2", "3"], spec.Categories);
        Assert.Equal(9, spec.Series.Single().Points[2].Value);
    }

    [Fact]
    public void NonFiniteValuesBecomeZeroInsteadOfBreakingLayout()
    {
        var chunks = Capture(_ => new[] { (1d, double.NaN), (2d, double.PositiveInfinity) }
            .Chart(p => p.Item1, p => p.Item2));

        var series = chunks.Single().Chart!.Series.Single();
        Assert.All(series.Points, point => Assert.Equal(0, point.Value));
    }

    [Fact]
    public void ChartWithoutResultsWriterIsSilent()
    {
        var previous = ResultsWriter.Current;
        ResultsWriter.Current = null;
        try
        {
            // 没有会话在跑时（例如别处引用本程序集）不能抛：与 Dump 同口径，只是没有地方可写。
            var returned = new[] { 1d, 2d }.Chart("数值");
            Assert.Equal([1d, 2d], returned);
        }
        finally
        {
            ResultsWriter.Current = previous;
        }
    }

    [Fact]
    public void ChartReturnsSourceSoItCanBeChained()
    {
        var source = new[] { 1d, 2d, 3d };

        var chunks = Capture(_ => Assert.Same(source, source.Chart("数值")));

        Assert.Single(chunks);
    }

    [Fact]
    public void SecondaryChartPutsSecondMetricOnRightAxis()
    {
        var rows = new[]
        {
            ("一月", 2180d, 0.21d),
            ("二月", 2640d, 0.26d),
        };

        var chunks = Capture(_ => rows.ChartSecondary(
            r => r.Item1,
            r => r.Item2,
            r => r.Item3,
            rightName: "毛利率",
            leftName: "收入",
            title: "收入与毛利率"));

        var spec = Assert.Single(chunks).Chart!;
        Assert.Equal(["收入", "毛利率"], spec.Series.Select(series => series.Name));
        // 轴号是这条契约的全部：两个系列都落在轴 0 就等于没做双轴，图上不会报错、只是贴底一条直线。
        Assert.Equal(0, spec.Series[0].Axis);
        Assert.Equal(1, spec.Series[1].Axis);
        Assert.Equal([0.21, 0.26], spec.Series[1].Points.Select(point => point.Value));
    }

    [Fact]
    public void UtilFacadeGoesThroughTheSameChartPipeline()
    {
        // 门面只转发：如果哪天两边分叉，图上看不出来，只有这条断言会响。
        var orders = new[] { ("成都", 10d), ("杭州", 20d) };

        var chunks = Capture(_ => Assert.Same(
            orders,
            Util.Chart(orders, o => o.Item1, o => o.Item2, "城市金额", ChartKind.Bar)));

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Chart, chunk.Kind);
        Assert.Equal("城市金额", chunk.Title);
        Assert.Equal(["成都", "杭州"], chunk.Chart!.Categories);
    }
}
