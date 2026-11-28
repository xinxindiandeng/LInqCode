using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// WPF 端把图表块拼进结果 HTML 的那一段。
/// </summary>
/// <remarks>
/// 这里不渲染界面（WebView 在单测里起不来），只钉住三件容易回归的事：
/// 拼出的是 SVG、标题不重复印两遍、HTML 里的尖括号被转义。
/// 图形本身对不对由 <c>LinqCode.Core.Tests</c> 的几何断言负责，两边不重复测同一件事。
/// </remarks>
public sealed class ChartHtmlTests
{
    private static ResultChunk ChartChunk(string? title, ChartSpec spec) => new(
        "query-1",
        1,
        ResultPayloadKind.Chart,
        title,
        null,
        null,
        null,
        DateTimeOffset.Now,
        Chart: spec);

    private static ChartSpec PieSpec(string? title) => new(
        title,
        ChartKind.Pie,
        [new ChartSeries("城市", [new ChartPoint("成都", 40), new ChartPoint("杭州", 60)])]);

    [Fact]
    public void ChartChunkBecomesInlineSvg()
    {
        var builder = new StringBuilder();
        ResultsView.AppendChartHtml(builder, ChartChunk("城市占比", PieSpec("城市占比")));

        var html = builder.ToString();
        Assert.Contains("class=\"lp-chart\"", html);
        Assert.Contains("<svg", html);
        Assert.Contains("</svg>", html);

        // 不带编号时不能出现 data-chart：脚本靠它回传，凭空出现一个 -1 之外的编号
        // 会让宿主去改一张不存在的图（下标越界，交互静默失效）。
        Assert.DoesNotContain("data-chart", html);
        // 饼图两块扇形 = 两条 path 或 circle，必须有填充色。
        Assert.Contains(ChartPalette.Light[0], html);
    }

    [Fact]
    public void IndexedChartCarriesInteractionCoordinates()
    {
        var builder = new StringBuilder();
        ResultsView.AppendChartHtml(builder, ChartChunk("城市占比", PieSpec("城市占比")), index: 2);

        var html = builder.ToString();

        // 编号给脚本回传用，data-w/data-h 给坐标还原用：SVG 用 max-width:100% 缩放，
        // 少了这两个数，「窗口一宽图例就点偏」只在宽窗口下复现。
        Assert.Contains("data-chart=\"2\"", html);
        Assert.Contains("data-w=\"720\"", html);
        Assert.Contains("data-h=\"280\"", html);
    }

    [Fact]
    public void HiddenSeriesIsRenderedAsHiddenLegendEntry()
    {
        var builder = new StringBuilder();
        var spec = PieSpec("城市占比");
        var state = ChartInteraction.Toggle(ChartViewState.Default, 0);

        ResultsView.AppendChartHtml(builder, ChartChunk("城市占比", spec), index: 0, state: state);

        var html = builder.ToString();

        // 被隐藏的那一项仍留在图例里（否则点不回来），只是色块透明度降到 0.3：
        // 判据直接找那个数值，比"看图例文字还在不在"更能发现"隐藏后整块被抽掉"。
        Assert.Contains("fill-opacity=\"0.3\"", html);
    }

    [Fact]
    public void TitleIsNotPrintedTwice()
    {
        var builder = new StringBuilder();
        ResultsView.AppendChartHtml(builder, ChartChunk("城市占比", PieSpec("城市占比")));

        // 图里已经画了标题，外面就不该再有一行 lp-title。
        Assert.DoesNotContain("lp-title", builder.ToString());
    }

    [Fact]
    public void UntitledChartFallsBackToBlockTitle()
    {
        var builder = new StringBuilder();
        ResultsView.AppendChartHtml(builder, ChartChunk("图表", PieSpec(null)));

        Assert.Contains("lp-title", builder.ToString());
        Assert.Contains("图表", builder.ToString());
    }

    [Fact]
    public void MarkupInTitleIsEscaped()
    {
        var builder = new StringBuilder();
        ResultsView.AppendChartHtml(builder, ChartChunk("a<b", PieSpec("a<b")));

        var html = builder.ToString();
        Assert.DoesNotContain("a<b", html);
        Assert.Contains("a&lt;b", html);
    }

    [Fact]
    public void DrillDownRequestTakesItsTextFromTheKernel()
    {
        var marker = new ChartMarker(0, "城市", "成都", 1234.5, 0, 0);

        // WPF 端不自己拼字符串：分类带引号、数值不带千分位，两个格式都只有内核一份实现。
        // 两前端各拼一次的话，「Arc 插进去能编译、WPF 插进去编译不过」迟早发生。
        Assert.Equal("\"成都\"", new ChartDrillDownRequest(marker, ChartInsertKind.Label).Text);
        Assert.Equal("1234.5", new ChartDrillDownRequest(marker, ChartInsertKind.Value).Text);

        // 状态栏那一句与悬浮提示同源：写错点也会在这里暴露（系列名/冒号形状）。
        Assert.Equal("城市 · 成都：1234.5", new ChartDrillDownRequest(marker, ChartInsertKind.Label).Description);
    }
}
