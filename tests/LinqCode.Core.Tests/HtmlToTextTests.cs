using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// HTML → 纯文本：终端输出、剪贴板兜底、WebView 降级三处共用这一份实现。
/// </summary>
/// <remarks>
/// 这组用例钉住的是「内容还在」而不是「排版好看」：只要标签没漏进文本、值没被吞掉，
/// 换个宿主（终端、记事本、降级面板）看到的就是同一段内容。
/// </remarks>
public sealed class HtmlToTextTests
{
    [Fact]
    public void TagsAreRemovedAndEntitiesDecoded()
    {
        var text = HtmlToText.Convert("<div><span>Grace</span><span>85</span></div>");

        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        Assert.Contains("Grace", text, StringComparison.Ordinal);
        Assert.Contains("85", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ScriptAndStyleBodiesAreDropped()
    {
        // 丢的是整段内容而不是只丢标签：只丢标签会把 JS 源码当正文打出来。
        var text = HtmlToText.Convert("<style>body{color:red}</style><script>var x = 1 < 2;</script><b>42</b>");

        Assert.Equal("42", text);
    }

    [Fact]
    public void TableRowsKeepOneLinePerRecord()
    {
        var text = HtmlToText.Convert(
            "<table><tr><td>Ada</td><td>36</td></tr><tr><td>Grace</td><td>85</td></tr></table>");

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("Ada", lines[0], StringComparison.Ordinal);
        Assert.Contains("Grace", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void NestedBlocksDoNotProduceBlankLines()
    {
        // 结果 HTML 的嵌套 div 会在同一处产生两个换行；保留空行会让横排输出的元素之间各空一行。
        var text = HtmlToText.Convert("<div class=\"a\"><div class=\"b\">a</div></div><div class=\"c\">b</div>");

        Assert.Equal(new[] { "a", "b" }, text.Split('\n'));
    }

    [Fact]
    public void NonBreakingSpaceDoesNotBreakTrimming()
    {
        // &nbsp; 解码成 U+00A0，普通 Trim 不移除它，行首会残留一个「看不见的空格」。
        var text = HtmlToText.Convert("&nbsp;&nbsp;Ada&nbsp;");

        Assert.Equal("Ada", text);
    }

    [Fact]
    public void InlineTagsDoNotInsertSpacesIntoChineseText()
    {
        // Markdown 的 <strong>/<code> 夹在中文里没有空格；按标签补空格会把句子读散。
        var markdown = HtmlToText.Convert(
            "<p class=\"lp-md-p\">这是<strong>粗体</strong>文本，<code class=\"lp-md-inline\">代码</code>。</p>");
        var raw = HtmlToText.Convert("<div>甲<span>乙</span>丙</div>");

        Assert.Equal("这是粗体文本，代码。", markdown);
        Assert.Equal("甲乙丙", raw);
    }

    [Fact]
    public void ImageTagsFallBackToAltText()
    {
        var text = HtmlToText.Convert(
            "<div class=\"lp-image\"><img alt=\"快照 &lt;1&gt;\" src=\"data:image/png;base64,AAAA\" /></div>"
            + "<div>后文<img src=\"data:image/png;base64,BBBB\" /></div>");

        Assert.Equal(new[] { "快照 <1>", "后文" }, text.Split('\n'));
    }

    [Fact]
    public void PlainTextPassesThrough()
    {
        Assert.Equal("hello from wpf", HtmlToText.Convert("hello from wpf"));
        Assert.Equal(string.Empty, HtmlToText.Convert(string.Empty));
        Assert.Equal(string.Empty, HtmlToText.Convert(null));
    }
}
