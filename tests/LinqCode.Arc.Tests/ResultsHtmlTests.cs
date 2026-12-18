using System.Globalization;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Results;
using LinqCode.Localization;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>HTML 导出与纯文本兜底必须包含图片块，且固定标记跟随当前语言。</summary>
[Collection("ArcLocalizationHub")]
public sealed class ResultsHtmlTests
{
    [Fact]
    public void DocumentEmbedsImageAsDataUriWithAltAndCaption()
    {
        var bytes = new byte[] { 137, 80, 78, 71 };
        var html = ResultsHtml.BuildDocument([new ImageResult("图表 <1>", bytes, "image/png")]);

        Assert.Contains("<figure class=\"lp-image\">", html, StringComparison.Ordinal);
        Assert.Contains("alt=\"图表 &lt;1&gt;\"", html, StringComparison.Ordinal);
        Assert.Contains("src=\"data:image/png;base64,iVBORw==\"", html, StringComparison.Ordinal);
        Assert.Contains("<figcaption>图表 &lt;1&gt;</figcaption>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void PlainTextUsesLocalizedImageAndChartMarkers()
    {
        var previous = ArcLocalizationHub.Current;
        try
        {
            ArcLocalizationHub.Current = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));

            var text = ResultsHtml.BuildPlainText(
                [new ImageResult("Snapshot", [1, 2, 3], "image/png")]);

            Assert.Contains("[Image] Snapshot", text, StringComparison.Ordinal);
        }
        finally
        {
            ArcLocalizationHub.Current = previous;
        }
    }

    [Fact]
    public void PlainTextImageMarkerWorksWithoutHub()
    {
        var text = ResultsHtml.BuildPlainText(
            [new ImageResult("快照", [1, 2, 3], "image/png")]);

        Assert.Contains("[图片] 快照", text, StringComparison.Ordinal);
    }

    [Fact]
    public void PlainTextGridEscapesSeparatorsAndPadsShortRows()
    {
        var grid = ResultDoubles.Grid(["A", "B"], ["含\t制表符", "两\n行"], ["only"]);

        var text = ResultsHtml.BuildPlainText([grid]);
        var lines = text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(["A\tB", "含 制表符\t两 行", "only\t"], lines);
    }
}
