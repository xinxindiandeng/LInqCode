using System.Text;
using LinqCode.Core.Charts;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 图表导出的契约测试。
/// </summary>
/// <remarks>
/// 这些断言不是在测「图好不好看」，而是在测**导出物能不能被独立打开**：
/// 缺 XML 声明、带 BOM、<c>&lt;title&gt;</c> 没转义，单测不写就没人会发现 ——
/// 界面上一切正常，只有把文件拖进 Inkscape / 浏览器时才暴露。
/// </remarks>
public sealed class ChartExportTests
{
    private static ChartSpec Sample(string? title = "月度收入", ChartKind kind = ChartKind.Bar) =>
        new(
            title,
            kind,
            [
                new ChartSeries("华东", [new ChartPoint("一月", 120), new ChartPoint("二月", 90)]),
                new ChartSeries("华南", [new ChartPoint("一月", 80), new ChartPoint("二月", 140)]),
            ]);

    [Fact]
    public void DocumentStartsWithXmlDeclarationAndKeepsTheSvgRoot()
    {
        var svg = ChartExport.BuildSvgDocument(Sample());

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"UTF-8\"", svg, StringComparison.Ordinal);
        Assert.Contains("<svg xmlns=\"http://www.w3.org/2000/svg\"", svg, StringComparison.Ordinal);
        // 背景矩形来自 ChartSvg.Render：导出的图不能是透明的，否则贴到深色底页面上只剩线条。
        Assert.Contains("fill=\"#FFFFFF\"", svg, StringComparison.Ordinal);
        Assert.EndsWith("</svg>", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void TitleElementCarriesTheChartTitle()
    {
        var svg = ChartExport.BuildSvgDocument(Sample("月度收入"));

        Assert.Contains("<title>月度收入</title>", svg, StringComparison.Ordinal);
        // desc 里带系列与分类数量：看一眼文件就知道这张图是不是最新的那次运行。
        Assert.Contains("2 个系列，2 个分类", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void UntitledChartFallsBackToKindName()
    {
        var svg = ChartExport.BuildSvgDocument(Sample(title: "   "));

        Assert.Contains("<title>柱状图</title>", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void DarkThemeUsesDarkBackground()
    {
        var svg = ChartExport.BuildSvgDocument(Sample(), dark: true);

        Assert.Contains("fill=\"#1E1E1E\"", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("fill=\"#FFFFFF\"", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void TitleWithMarkupIsEscaped()
    {
        // 标题来自用户脚本，随时可能带 < 或 &。转义漏了就是「导出的文件打不开」。
        var svg = ChartExport.BuildSvgDocument(Sample("收入<同比>&增长"));

        Assert.Contains("<title>收入&lt;同比&gt;&amp;增长</title>", svg, StringComparison.Ordinal);
        Assert.DoesNotContain("<title>收入<", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void WrittenFileHasNoBom()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "chart.svg");
            ChartExport.WriteSvg(path, Sample());

            var bytes = File.ReadAllBytes(path);
            // UTF-8 BOM 会让部分查看器在图前多出一个方块，Svg 规范本身允许省略。
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            Assert.StartsWith("<?xml", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SingleChartWritesExactlyTheTargetPath()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "only.svg");
            var written = ChartExport.WriteAll([Sample()], path);

            Assert.Equal([path], written);
            Assert.True(File.Exists(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void MultipleChartsGetZeroPaddedSuffixes()
    {
        var directory = CreateDirectory();
        try
        {
            var target = Path.Combine(directory, "charts.svg");
            var written = ChartExport.WriteAll([Sample("A"), Sample("B")], target);

            Assert.Equal(2, written.Count);
            Assert.Equal(Path.Combine(directory, "charts-01.svg"), written[0]);
            Assert.Equal(Path.Combine(directory, "charts-02.svg"), written[1]);
            Assert.All(written, path => Assert.True(File.Exists(path), path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SuggestFileNameStripsPathCharacters()
    {
        var at = new DateTimeOffset(2026, 11, 25, 23, 15, 0, TimeSpan.FromHours(8));
        var name = ChartExport.SuggestFileName(Sample("收入/毛利: 趋势"), at);

        Assert.Equal("收入毛利-趋势-20261125-231500.svg", name);
        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain(':', name);
    }

    [Fact]
    public void SuggestFileNameAddsOrderWhenExportingMany()
    {
        var at = new DateTimeOffset(2026, 11, 25, 23, 15, 0, TimeSpan.FromHours(8));
        var name = ChartExport.SuggestFileName(Sample("销量"), at, index: 2, total: 3);

        Assert.Equal("销量-20261125-231500-02.svg", name);
    }

    [Theory]
    [InlineData(ChartKind.Line, "折线图")]
    [InlineData(ChartKind.Bar, "柱状图")]
    [InlineData(ChartKind.Pie, "饼图")]
    [InlineData(ChartKind.Area, "面积图")]
    [InlineData(ChartKind.Scatter, "散点图")]
    [InlineData(ChartKind.Radar, "雷达图")]
    [InlineData(ChartKind.Funnel, "漏斗图")]
    public void EveryKindHasAName(ChartKind kind, string expected)
    {
        // 新增图形忘了在这里加名字时，导出文件名会统一变成「图表」，而后台不会报错。
        Assert.Equal(expected, ChartExport.KindName(kind));
    }

    [Fact]
    public void ExportedDocumentRendersEveryKind()
    {
        foreach (var kind in Enum.GetValues<ChartKind>())
        {
            var svg = ChartExport.BuildSvgDocument(Sample(kind: kind));
            Assert.Contains("<svg", svg, StringComparison.Ordinal);
            Assert.EndsWith("</svg>", svg, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EmptySpecStillProducesAnOpenableDocument()
    {
        var svg = ChartExport.BuildSvgDocument(null);

        // 空数据不是异常：用户跑了个空查询点导出，得到一张空图比弹错误合理。
        Assert.StartsWith("<?xml", svg, StringComparison.Ordinal);
        Assert.Contains("<title>", svg, StringComparison.Ordinal);
    }

    [Fact]
    public void SuggestedPngNameKeepsTheSameStemSoBothFormatsSortTogether()
    {
        var at = new DateTimeOffset(2026, 11, 25, 23, 15, 0, TimeSpan.FromHours(8));

        var svg = ChartExport.SuggestFileName(Sample("销量"), at, index: 2, total: 3);
        var png = ChartExport.SuggestFileName(Sample("销量"), at, 2, 3, ChartExport.PngExtension);

        // 只差扩展名：同一次导出的两种格式在文件管理器里相邻，不会「找得到图找不到矢量」。
        Assert.Equal(svg[..^4], png[..^4]);
        Assert.EndsWith(".png", png, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpandTargetsPadsOrderForBothFormats()
    {
        var directory = CreateDirectory();
        try
        {
            var pngPaths = ChartExport.ExpandTargets(3, Path.Combine(directory, "图.png"), ChartExport.PngExtension);

            Assert.Equal(new[] { "图-01.png", "图-02.png", "图-03.png" }, pngPaths.Select(Path.GetFileName));

            // 单张不补序号：补了会让用户以为还有别的图没导出。
            Assert.Equal(
                new[] { Path.Combine(directory, "图.png") },
                ChartExport.ExpandTargets(1, Path.Combine(directory, "图.png"), ChartExport.PngExtension));

            // 零张不产出路径：调用方据此走「结果里本来就没图」的分支。
            Assert.Empty(ChartExport.ExpandTargets(0, Path.Combine(directory, "图.png")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExportPaletteIsSharedBetweenFormats()
    {
        // SVG 外壳与 PNG 光栅化都取这两个色：各写一份迟早出现「SVG 白底、PNG 米白」。
        Assert.Equal("#FFFFFF", ChartExport.BackgroundFor(dark: false));
        Assert.Equal("#1E1E1E", ChartExport.BackgroundFor(dark: true));
        Assert.Equal("#D4D4D4", ChartExport.ForegroundFor(dark: true));
        Assert.Contains($"fill=\"{ChartExport.BackgroundFor(dark: true)}\"", ChartExport.BuildSvgDocument(Sample(), dark: true));
    }

    [Fact]
    public void ExtensionOfFollowsTheFormat()
    {
        Assert.Equal("svg", ChartExport.ExtensionOf(ChartExportFormat.Svg));
        Assert.Equal("png", ChartExport.ExtensionOf(ChartExportFormat.Png));
    }

    private static string CreateDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "lp-chart-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
