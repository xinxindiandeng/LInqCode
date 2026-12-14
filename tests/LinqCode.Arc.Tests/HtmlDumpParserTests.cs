using LINQPad;
using LinqCode.Arc.Services.Results;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// HTML 结果块 → 原生块的解析（服务层，界面只负责画）。
/// </summary>
/// <remarks>
/// 这些用例的输入全是 <c>LinqCode.Runtime</c> 里 <c>HtmlResultsFormatter</c> 的真实输出形态，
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
    public void DataUriImageBecomesAnImageBlock()
    {
        // Util.Image 的输出形态：内嵌 base64，字节要从 data URI 原样还原（截断或换行都会解不出来）。
        const string html = """
            <div class="lp-image"><img alt="image" src="data:image/png;base64,iVBORw0KGgo=" /></div>
            """;

        var image = Assert.IsType<ImageResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));

        Assert.Equal("image/png", image.Mime);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, image.Data);
    }

    [Fact]
    public void ExternalImageSourceFallsBackToAltText()
    {
        // 功能层只发 data URI；真出现外链时不能显示裂图，至少把 alt 留在结果里。
        const string html = """
            <div class="lp-image"><img alt="北岸书店 logo" src="https://example.com/a.png" /></div>
            """;

        var text = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));
        Assert.Equal("北岸书店 logo", text.Text);
    }

    [Fact]
    public void HorizontalRunIsJoinedIntoOneLine()
    {
        // Arc 的结果块是纵向堆叠的，没有横向布局；同一行的多个值并成一块，保住「它们是一组」。
        const string html = """
            <div class="lp-hrun" style="display:flex"><div class="lp-run-item"><div class="lp-dump"><span class="lp-number">1</span></div></div><div class="lp-run-item"><div class="lp-dump"><span class="lp-string">北岸书店</span></div></div></div>
            """;

        var text = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "输出")));
        Assert.Equal("1  北岸书店", text.Text);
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

    [Fact]
    public void NestedObjectCellIsFlattenedToTheCollapsedSummary()
    {
        // 单元格里的嵌套表格本来就是压平成一行文本的，折叠让那一行变短：
        // 层级交给内核 ResultNesting，解析器只负责把折叠后的 HTML 读成表格。
        const string html = """
            <div class="lp-dump"><table class="lp-table" data-lp-name="订单"><tr><th>订单</th><th>Value</th></tr>
            <tr><td class="lp-key">Id</td><td><span class="lp-number">1</span></td></tr>
            <tr><td class="lp-key">客户</td><td><table class="lp-table" data-lp-name="客户"><tr><th>客户</th><th>Value</th></tr>
            <tr><td class="lp-key">Name</td><td><span class="lp-string">张三</span></td></tr>
            <tr><td class="lp-key">City</td><td><span class="lp-string">成都</span></td></tr></table></td></tr></table></div>
            """;

        var expanded = Assert.IsType<GridResult>(Assert.Single(HtmlDumpParser.Parse(html, "订单")));
        Assert.Contains("张三", expanded.Rows[1].Cells[1].Text, StringComparison.Ordinal);

        var collapsed = Assert.IsType<GridResult>(Assert.Single(HtmlDumpParser.Parse(html, "订单", level: 0)));
        Assert.Equal("客户 {2}", collapsed.Rows[1].Cells[1].Text);
    }

    [Fact]
    public void PreformattedBlocksKeepTheirLineBreaks()
    {
        // 异常栈、代码片段、多行文本都在 <pre> 里：压成一行等于把结构抹掉。
        const string html = """
            <div class="lp-dump"><pre>第一行
            第二行
               缩进</pre></div>
            """;

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "栈")));

        Assert.Contains('\n', item.Text);
        Assert.Contains("第二行", item.Text, StringComparison.Ordinal);
        Assert.Contains("   缩进", item.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void DetailsContentIsExpandedInsteadOfDropped()
    {
        // Arc 没有折叠控件；旧实现把 <details> 当普通元素走 default 分支，
        // 只留下压平后的一行字，结构信息全丢。现在逐层展开，内容一条不少。
        const string html = """
            <div class="lp-dump"><details><summary>更多</summary><p>细节内容</p></details></div>
            """;

        var items = HtmlDumpParser.Parse(html, "Dump");

        Assert.Contains(items, item => item is TextResult text && text.Text.Contains("更多", StringComparison.Ordinal));
        Assert.Contains(items, item => item is TextResult text && text.Text.Contains("细节内容", StringComparison.Ordinal));
    }

    [Fact]
    public void LinksKeepTheTargetAddress()
    {
        const string html = """
            <div class="lp-dump"><a href="https://example.com">站点</a></div>
            """;

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));

        Assert.Contains("站点", item.Text, StringComparison.Ordinal);
        Assert.Contains("https://example.com", item.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ParagraphsAndListItemsBecomeText()
    {
        const string html = """
            <div class="lp-dump"><ul><li>第一条</li><li>第二条</li></ul><p>结语</p></div>
            """;

        var texts = HtmlDumpParser.Parse(html, "Dump")
            .OfType<TextResult>()
            .Select(item => item.Text)
            .ToArray();

        Assert.Contains("第一条", texts);
        Assert.Contains("第二条", texts);
        Assert.Contains("结语", texts);
    }

    [Fact]
    public void MarkdownInlineMarkupKeepsTheSurroundingText()
    {
        // Util.Markdown 的段落是「文字 + <strong>/<code> + 文字」的行内混合；
        // 只遍历子元素时两侧的纯文本节点会被整段丢掉，用户只看到加粗片段。
        const string html = """
            <div class="lp-dump"><div class="lp-control lp-md"><h1 class="lp-md-h">标题 <strong>加粗</strong></h1>
            <p class="lp-md-p">正文 <strong>粗体</strong> 与 <code class="lp-md-inline">代码</code></p></div></div>
            """;

        var texts = HtmlDumpParser.Parse(html, "Dump")
            .OfType<TextResult>()
            .Select(item => item.Text)
            .ToArray();

        Assert.Contains("标题 加粗", texts);
        Assert.Contains("正文 粗体 与 代码", texts);
    }

    [Fact]
    public void LineBreakInsideParagraphKeepsBothLines()
    {
        // Util.RawHtml("<p>第一行<br/>第二行</p>")：旧实现因为 p 里有子元素就下钻，
        // 两个文本节点都不在子元素里，整段变成空块。
        const string html = """<div class="lp-dump"><p>第一行<br/>第二行</p></div>""";

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));

        Assert.Equal("第一行\n第二行", item.Text);
    }

    [Fact]
    public void InlineBoldKeepsTheTextAroundIt()
    {
        const string html = """<div class="lp-dump"><div>文字 <b>粗</b> 结尾</div></div>""";

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));

        Assert.Equal("文字 粗 结尾", item.Text);
    }

    [Fact]
    public void TableWithTheadAndTbodyBecomesGrid()
    {
        // 手写 / 第三方 HTML 的表格按标准套 thead / tbody；只认 table 的直接 tr 时整块是空的。
        const string html = """
            <table><thead><tr><th>甲</th><th>乙</th></tr></thead>
            <tbody><tr><td>1</td><td>2</td></tr><tr><td>3</td><td>4</td></tr></tbody></table>
            """;

        var grid = Assert.IsType<GridResult>(Assert.Single(HtmlDumpParser.Parse(html, "表")));

        Assert.Equal(["甲", "乙"], grid.Columns.Select(column => column.Header));
        Assert.Equal(2, grid.Rows.Count);
        Assert.Equal("3", grid.Rows[1].Cells[0].Text);
    }
}
