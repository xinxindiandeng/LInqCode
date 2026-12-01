using LINQPad;
using LINQPad.Controls;
using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 控件渲染契约：<c>LINQPad.Controls</c> 下的控件渲染成什么标记，以及 Dump 之后结果区长什么样。
/// </summary>
/// <remarks>
/// 断言看的是「命中了哪些元素」，不写死整段 HTML —— 属性顺序、样式串拼接方式都是实现细节，
/// 写死会让每次微调样式都红一片，而真正的破坏（少一个 <c>td</c>、丢了转义）反而被淹没。
/// </remarks>
public sealed class ControlsRenderingTests
{
    private static List<ResultChunk> Capture(Action action)
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("query-controls", chunks.Add);
        var previous = ResultsWriter.Current;
        ResultsWriter.Current = writer;
        try
        {
            action();
        }
        finally
        {
            ResultsWriter.Current = previous;
        }

        return chunks;
    }

    [Fact]
    public void ControlsLiveInTheLinqPadControlsNamespace()
    {
        // 旧脚本写的是 using LINQPad.Controls; —— 命名空间对不上就是 CS0246。
        Assert.Equal("LINQPad.Controls", typeof(Control).Namespace);
        Assert.Equal("LINQPad.Controls", typeof(Table).Namespace);
        Assert.Equal("LINQPad.Controls", typeof(ScaleMode).Namespace);
    }

    [Fact]
    public void DivRendersItsTagAndChildren()
    {
        var html = new Div(new Span("甲"), new Span("乙")).ToHtml();

        Assert.Contains("<div", html, StringComparison.Ordinal);
        Assert.Contains("<span", html, StringComparison.Ordinal);
        Assert.Contains("甲", html, StringComparison.Ordinal);
        Assert.Contains("乙", html, StringComparison.Ordinal);
        Assert.Contains("</div>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TextIsEscapedButLiteralIsNot()
    {
        var escaped = new Span("<b>x</b>").ToHtml();
        var raw = new Literal("<b>x</b>").ToHtml();

        Assert.Contains("&lt;b&gt;", escaped, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>x</b>", escaped, StringComparison.Ordinal);
        Assert.Contains("<b>x</b>", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void InvisibleControlRendersDisplayNone()
    {
        var span = new Span("隐藏") { Visible = false };

        Assert.Contains("display:none", span.ToHtml(), StringComparison.Ordinal);
    }

    [Fact]
    public void TableRendersHeaderRowAsTh()
    {
        var table = new Table();
        table.Rows.Add(new TableRow(true, new TableCell(new Span("名称")), new TableCell(new Span("数量"))));
        table.Rows.Add(new TableRow(new TableCell(new Span("苹果")), new TableCell(new Span("3"))));

        var html = table.ToHtml();

        Assert.Contains("<table", html, StringComparison.Ordinal);
        Assert.Contains("<th", html, StringComparison.Ordinal);
        Assert.Contains("名称", html, StringComparison.Ordinal);
        // 表头行之外仍是 td：Arc 端靠「首行有没有 th」判断表头，多一个 th 就会把数据行当表头。
        Assert.Contains("<td", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TableCellColSpanAndRowSpanReachTheMarkup()
    {
        var cell = new TableCell(new Span("合并")) { ColSpan = 2, RowSpan = 3 };

        var html = cell.ToHtml();

        Assert.Contains("colspan=\"2\"", html, StringComparison.Ordinal);
        Assert.Contains("rowspan=\"3\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TableCellStylesFlowDownWithoutOverwritingCellOwnValues()
    {
        var table = new Table();
        table.CellStyles["padding"] = "6px";
        table.CellStyles["text-align"] = "right";

        var own = new TableCell(new Span("自带对齐")) { CssClass = "own" };
        own.Styles["text-align"] = "left";

        table.Rows.Add(new TableRow(own));

        var html = table.ToHtml();

        // 表格统一下发的 padding 生效
        Assert.Contains("padding:6px", html, StringComparison.Ordinal);
        // 单元格自己设过的 text-align 不被覆盖
        Assert.Contains("text-align:left", html, StringComparison.Ordinal);
        Assert.DoesNotContain("text-align:right", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageBytesBecomeAnInlineDataUri()
    {
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01 };

        var html = new Image(png, ScaleMode.Unscaled).ToHtml();

        Assert.Contains("<img", html, StringComparison.Ordinal);
        Assert.Contains("src=\"data:image/png;base64,", html, StringComparison.Ordinal);
        // Unscaled 不该写 max-width：写了就等于「按可用宽度缩放」。
        Assert.DoesNotContain("max-width", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageRejectsRemoteAddresses()
    {
        // 结果区 WebView 没有出网白名单，放行一个 http 图片地址等于开了个后门。
        Assert.Throws<ArgumentException>(() => new Image("https://example.com/a.png", ScaleMode.SystemDefault).ToHtml());
    }

    [Fact]
    public void MarkdownViewerReusesTheSameRendererAsUtilMarkdown()
    {
        var html = new MarkdownViewer("## 结论\n\n- 第一条").ToHtml();

        Assert.Contains("<h2", html, StringComparison.Ordinal);
        Assert.Contains("结论", html, StringComparison.Ordinal);
        Assert.Contains("<li>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void HyperlinkRendersHrefAndAcceptsTheCallbackForm()
    {
        Assert.Contains("href=\"https://example.com\"", new Hyperlink("站点", "https://example.com").ToHtml(), StringComparison.Ordinal);

        // onClick 形态现在走事件回传通道，构造不再抛；点击能不能回来由交互测试覆盖。
        var link = new Hyperlink("点我", _ => { });
        Assert.Equal("点我", link.Text);
        Assert.Empty(link.HRef);
    }

    [Fact]
    public void SvgOuterXmlIsSplitIntoSizeAndContent()
    {
        var svg = new Svg("<svg width=\"120\" height=\"80\" viewBox=\"0 0 12 8\"><circle r=\"4\" /></svg>");

        Assert.Equal("120", svg.WidthString);
        Assert.Equal("0 0 12 8", svg.ViewBox);
        Assert.Contains("<circle", svg.Content, StringComparison.Ordinal);

        svg.Width = 240;
        var html = svg.ToHtml();
        Assert.Contains("width=\"240\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void DumpingAControlEmitsOneHtmlChunk()
    {
        var chunks = Capture(() => new Label("就一行字").Dump());

        var chunk = Assert.Single(chunks);
        Assert.Equal(ResultPayloadKind.Html, chunk.Kind);
        Assert.Contains("就一行字", chunk.Html, StringComparison.Ordinal);
        Assert.Contains("<label", chunk.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void PlainTextFlattensTheWholeTree()
    {
        var panel = new Div(new Span("甲"), new Span("乙"), new Span("丙"));

        Assert.Equal("甲乙丙", panel.ToPlainText());
    }

    [Fact]
    public void ChildSelectorRulesBecomeAScopedStyleBlock()
    {
        var div = new Div(new Span("子"));
        div.CssChildRules["span"]["color"] = "red";

        var html = div.ToHtml();

        Assert.Contains("<style>", html, StringComparison.Ordinal);
        Assert.Contains("#lpctl-", html, StringComparison.Ordinal);
        Assert.Contains("span{color:red;}", html, StringComparison.Ordinal);
    }
}
