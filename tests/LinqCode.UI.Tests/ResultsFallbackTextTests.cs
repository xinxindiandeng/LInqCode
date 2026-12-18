using System.Globalization;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Charts;
using LinqCode.Localization;
using LinqCode.UI.Localization;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// 结果区降级文本：WebView2 不可用时用户能看到的就只有它。
/// </summary>
/// <remarks>
/// 这条链路以前只用 <c>chunk.Text</c>，而 WPF 把对象图渲染成 HTML（不产 Text），
/// 于是浏览器进程一崩，降级文本就是空字符串 —— 结果区一片空白。
/// 这组用例钉住「HTML 也能抽出可读内容」。
/// </remarks>
public sealed class ResultsFallbackTextTests
{
    [Fact]
    public void HtmlBecomesReadableText()
    {
        var html = "<div class=\"lp-table\"><span>Grace</span><span>85</span></div>";

        var text = ResultsView.ToPlainText(html);

        Assert.Contains("Grace", text, StringComparison.Ordinal);
        Assert.Contains("85", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BlockEndsAndBreaksBecomeNewlines()
    {
        var html = "<table><tr><td>Ada</td></tr><tr><td>Linus</td></tr></table>";

        var text = ResultsView.ToPlainText(html);

        Assert.Equal(new[] { "Ada", "Linus" }, text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void EntitiesAreDecoded()
    {
        // 结果 HTML 里的 &lt; 必须还原成 <，否则用户看到的是「&lt;」而不是真实内容。
        var text = ResultsView.ToPlainText("<span>a &lt; b &amp;&amp; c &gt; d</span>");

        Assert.Equal("a < b && c > d", text);
    }

    [Fact]
    public void ScriptAndStyleAreDropped()
    {
        // 脚本与样式是给浏览器的，不是结果内容；降级文本里出现一大段 JS 只会误导。
        var text = ResultsView.ToPlainText(
            "<style>body{color:red}</style><script>window.x = 1;</script><span>42</span>");

        Assert.Equal("42", text);
    }

    [Fact]
    public void GridAndChartChunksProduceTextWithoutHtml()
    {
        using var _ = HubFor("en-US");
        var grid = new ResultChunk(
            "query-1",
            1,
            ResultPayloadKind.Grid,
            "Orders",
            null,
            null,
            null,
            DateTimeOffset.Now,
            new GridPayload(["Name", "Note"], [["A", "x\ty"], ["B", null]], 2));
        var chart = new ResultChunk(
            "query-1",
            2,
            ResultPayloadKind.Chart,
            null,
            null,
            null,
            null,
            DateTimeOffset.Now,
            Chart: new ChartSpec("Sales", ChartKind.Line, []));

        var text = ResultsView.BuildFallbackText([grid, chart]);
        var lines = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(["Name\tNote", "A\tx y", "B\t", "[Chart] Sales"], lines);
    }

    [Fact]
    public void ImageHtmlFallsBackToAltText()
    {
        var image = new ResultChunk(
            "query-1",
            1,
            ResultPayloadKind.Html,
            null,
            null,
            "<div class=\"lp-image\"><img alt=\"Snapshot\" src=\"data:image/png;base64,AAAA\" /></div>",
            null,
            DateTimeOffset.Now);

        Assert.Equal("Snapshot", ResultsView.BuildFallbackText([image]).Trim());
    }

    [Fact]
    public void GridFallbackPadsShortRowsAndDropsCellsBeyondColumns()
    {
        var grid = new ResultChunk(
            "query-1",
            1,
            ResultPayloadKind.Grid,
            null,
            null,
            null,
            null,
            DateTimeOffset.Now,
            new GridPayload(["A", "B"], [["only"], ["x", "y", "extra"]], 2));

        var text = ResultsView.BuildFallbackText([grid]);
        var lines = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(["A\tB", "only\t", "x\ty"], lines);
    }

    [Fact]
    public void PlainStringPassesThrough()
    {
        Assert.Equal("hello from wpf", ResultsView.ToPlainText("hello from wpf"));
        Assert.Equal(string.Empty, ResultsView.ToPlainText(string.Empty));
    }

    private static IDisposable HubFor(string culture)
    {
        var previous = LocalizationHub.Current;
        LocalizationHub.Current = Localizer.Create(CultureInfo.GetCultureInfo(culture));
        return new RestoreHub(previous);
    }

    private sealed class RestoreHub(ILocalizer? previous) : IDisposable
    {
        public void Dispose() => LocalizationHub.Current = previous;
    }
}
