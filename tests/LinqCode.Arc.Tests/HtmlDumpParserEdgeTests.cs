using LinqCode.Arc.Services.Results;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// HTML 结果解析与表格列宽的边界：异常堆栈换行、未知块容器里的结构、Unicode 显示宽度。
/// </summary>
public sealed class HtmlDumpParserEdgeTests
{
    [Fact]
    public void ExceptionKeepsStackLineBreaksAndIndentation()
    {
        const string html = """
            <div class="lp-dump"><div class="lp-exception"><div class="lp-ex-type">System.InvalidOperationException</div>
            <pre>   at A.Run()
               at B.Main()</pre></div></div>
            """;

        var error = Assert.IsType<ErrorResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));

        Assert.Equal(
            "System.InvalidOperationException\n   at A.Run()\n   at B.Main()",
            error.Message);
    }

    [Fact]
    public void FigureAndSectionContainersKeepNestedStructure()
    {
        const string imageHtml = """
            <figure><img alt="图说" src="data:image/png;base64,iVBORw0KGgo=" /><figcaption>图说</figcaption></figure>
            """;
        var imageItems = HtmlDumpParser.Parse(imageHtml, "Dump");
        var image = Assert.Single(imageItems.OfType<ImageResult>());
        Assert.Equal("image/png", image.Mime);

        const string tableHtml = """
            <section><table><tr><th>甲</th><th>乙</th></tr><tr><td>1</td><td>2</td></tr></table></section>
            """;
        var grid = Assert.IsType<GridResult>(Assert.Single(HtmlDumpParser.Parse(tableHtml, "表")));
        Assert.Equal(["甲", "乙"], grid.Columns.Select(column => column.Header));
        Assert.Equal("2", grid.Rows[0].Cells[1].Text);
    }

    [Fact]
    public void DisplayWidthCountsRunesNotUtf16Units()
    {
        // 10 个 emoji = 10 个码点 * 2 宽 = 20，宽约 20 + 20 * 7.6 = 172；旧实现按代理对逐 char
        // 计数得到 40 宽，顶到 280 上限。
        var emoji = GridLayout.Build(
            "t",
            ["x"],
            [new string?[] { string.Concat(Enumerable.Repeat("😀", 10)) }]);
        Assert.InRange(emoji.Columns[0].Width, 170, 174);

        // e + 组合重音是 1 个字符宽：10 组共 10 宽 ≈ 96；旧实现算成 20 宽 ≈ 172。
        var combining = GridLayout.Build(
            "t",
            ["x"],
            [new string?[] { string.Concat(Enumerable.Repeat("e\u0301", 10)) }]);
        Assert.InRange(combining.Columns[0].Width, 94, 98);

        // 零宽空格不占位：只剩下限 48；旧实现会把它当普通字符撑宽。
        var zeroWidth = GridLayout.Build(
            "t",
            ["x"],
            [new string?[] { string.Concat(Enumerable.Repeat("\u200B", 20)) }]);
        Assert.Equal(48, zeroWidth.Columns[0].Width);
    }
}
