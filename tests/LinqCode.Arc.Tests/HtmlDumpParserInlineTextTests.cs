using LINQPad;
using LinqCode.Arc.Services.Results;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 行内标记与预格式换行的文字还原：源里没写的空格不能补，写了的换行不能丢。
/// </summary>
public sealed class HtmlDumpParserInlineTextTests
{
    [Fact]
    public void InlineMarkupDoesNotInventSpaces()
    {
        // 源里没写的空格不能补：Markdown 的中文加粗/行内代码常紧贴正文与标点。
        const string html = """
            <div class="lp-dump"><p class="lp-md-p">这是<strong>粗体</strong>文本，<code class="lp-md-inline">代码</code>。</p></div>
            """;

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));

        Assert.Equal("这是粗体文本，代码。", item.Text);
    }

    [Fact]
    public void AdjacentInlineElementsStayTogether()
    {
        const string html = """<div class="lp-dump"><div><span>A</span><span>B</span><em>C</em></div></div>""";

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));

        Assert.Equal("ABC", item.Text);
    }

    [Fact]
    public void LineBreakInsidePreformattedBlockIsPreserved()
    {
        const string html = """<div class="lp-dump"><pre>第一行<br/>第二行</pre></div>""";

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "代码")));

        Assert.Equal("第一行\n第二行", item.Text);
    }

    [Fact]
    public void MarkdownViewerOutputRoundTripsWithoutInventedSpaces()
    {
        var viewer = new LINQPad.Controls.MarkdownViewer("这是**粗体**文本，`代码`。");
        var html = $"<div class=\"lp-dump\">{viewer.Html}</div>";

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "说明")));

        Assert.Equal("这是粗体文本，代码。", item.Text);
    }
}
