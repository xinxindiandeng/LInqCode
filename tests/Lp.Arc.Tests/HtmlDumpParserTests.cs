using Lp.Arc.Services.Results;
using Xunit;

namespace Lp.Arc.Tests;

/// <summary>
/// HTML 结果块 → 原生块的解析（服务层，界面只负责画）。
/// </summary>
/// <remarks>
/// 这些用例的输入全是 <c>Lp.Runtime</c> 里 <c>HtmlResultsFormatter</c> 的真实输出形态，
/// 不是手搓的示例：解析器的价值就在于「换了个前端，功能层的产物还能看得懂」。
/// </remarks>
public sealed class HtmlDumpParserTests
{
    [Fact]
    public void CollectionBecomesTable()
    {
        const string html = """
            <div class="lp-dump"><table class="lp-table"><tr><th>#</th><th>Customer</th></tr>
            <tr><td class="lp-type">1</td><td><span class="lp-string">北岸书店</span></td></tr>
            <tr><td class="lp-type">2</td><td><span class="lp-string">远山咖啡</span></td></tr></table></div>
            """;

        var items = HtmlDumpParser.Parse(html, "Dump");

        var grid = Assert.IsType<GridResult>(Assert.Single(items));
        Assert.Equal(["#", "Customer"], grid.Columns.Select(column => column.Header));
        Assert.Equal(2, grid.Rows.Count);
        Assert.Equal("北岸书店", grid.Rows[0].Cells[1].Text);
        Assert.Equal("2", grid.Rows[1].Cells[0].Text);
    }

    [Fact]
    public void TitleDivIsNotRepeatedAsBody()
    {
        // Dump("总额") 会先输出一个 lp-title，再由块标题显示一次；两处都显示就成了「总额 总额」。
        const string html = """
            <div class="lp-title">总额</div><div class="lp-dump"><span class="lp-number">4420</span></div>
            """;

        var items = HtmlDumpParser.Parse(html, "总额");

        var text = Assert.IsType<TextResult>(Assert.Single(items));
        Assert.Equal("4420", text.Text);
    }

    [Fact]
    public void MultipleRootElementsAreParsed()
    {
        // 标题 div + 内容 div 是并排的两个根；直接 XDocument.Parse 会抛「多个根元素」，
        // 早期版本因此退化成显示原始 HTML —— 这条用例守的就是这个回归。
        const string html = """
            <div class="lp-title">合计</div><div class="lp-dump"><span class="lp-number">7</span></div>
            """;

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "合计")));
        Assert.DoesNotContain("<div", item.Text, StringComparison.Ordinal);
        Assert.Equal("7", item.Text);
    }

    [Fact]
    public void BrokenMarkupFallsBackToRawText()
    {
        const string html = "<div class=\"lp-dump\"><table><tr><td>未闭合";

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));
        Assert.Contains("未闭合", item.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ExceptionBlockBecomesErrorItem()
    {
        const string html = """
            <div class="lp-dump"><div class="lp-exception"><div class="lp-ex-type">System.NullReferenceException</div>
            <pre>Object reference not set to an instance of an object.</pre></div></div>
            """;

        var error = Assert.IsType<ErrorResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));
        Assert.Contains("NullReferenceException", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyHtmlStillProducesABlock()
    {
        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(string.Empty, "Dump")));
        Assert.Equal(string.Empty, item.Text);
    }

    [Fact]
    public void ColumnWidthFollowsContentAndStaysBounded()
    {
        // 宽度按内容估算：中文按两个西文宽度算，且夹在 [48, 280] 之间，
        // 否则要么挤成一列省略号，要么把横向滚动条顶出来。
        var shortColumn = GridLayout.Build("t", ["a"], [new string?[] { "b" }]);
        var longColumn = GridLayout.Build("t", ["x"], [new string?[] { new string('w', 400) }]);
        var cjkColumn = GridLayout.Build("t", ["城市"], [new string?[] { "杭州" }]);

        Assert.Equal(48, shortColumn.Columns[0].Width);
        Assert.Equal(280, longColumn.Columns[0].Width);
        Assert.True(cjkColumn.Columns[0].Width > shortColumn.Columns[0].Width);
    }

    [Fact]
    public void GridPayloadNullCellIsShownAsNull()
    {
        var grid = GridLayout.Build("t", ["值"], [new string?[] { null }]);

        Assert.Equal("null", grid.Rows[0].Cells[0].Text);
    }
}
