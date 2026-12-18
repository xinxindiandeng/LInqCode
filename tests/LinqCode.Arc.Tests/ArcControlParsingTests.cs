using LinqCode.Arc.Services.Results;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 控件块（<c>data-lp-ctl</c>）→ 原生控件节点。
/// </summary>
/// <remarks>
/// 输入取自 <c>.tmp/audit-control/controls.json</c> 的真实产物：旧行为把整块塌成一行
/// 「打招呼记住我甲乙文档」，这三条用例守的是「别再塌」。
/// </remarks>
public sealed class ArcControlParsingTests
{
    [Fact]
    public void ControlsBecomeControlResultInDocumentOrder()
    {
        const string html = """
            <div class="lp-title">交互控件</div><div class="lp-dump"><div class="lp-control"><input id="lpctl-2" data-lp-ctl="lpctl-2" class="lp-control lp-textbox" type="text" value="姓名" /><button id="lpctl-3" data-lp-ctl="lpctl-3" class="lp-control" type="button">打招呼</button><span id="lpctl-1" data-lp-ctl="lpctl-1" class="lp-control lp-checkbox"><input id="lpctl-1-in" class="lp-control" type="checkbox" /><label class="lp-control" for="lpctl-1-in">记住我</label></span><select id="lpctl-4" data-lp-ctl="lpctl-4" class="lp-control lp-select"><option value="0" selected="selected">甲</option><option value="1">乙</option></select><input id="lpctl-5" data-lp-ctl="lpctl-5" class="lp-control lp-range" type="range" min="0" max="10" value="0" step="1" /><a href="https://example.com" class="lp-control">文档</a></div></div>
            """;

        var result = Assert.IsType<ControlResult>(Assert.Single(HtmlDumpParser.Parse(html, "交互控件")));

        Assert.Equal(6, result.Nodes.Count);
        Assert.Equal("姓名", Assert.IsType<TextBoxNode>(result.Nodes[0]).Text);
        Assert.Equal("打招呼", Assert.IsType<ButtonNode>(result.Nodes[1]).Text);
        var check = Assert.IsType<CheckNode>(result.Nodes[2]);
        Assert.Equal("记住我", check.Text);
        Assert.False(check.IsChecked);
        var select = Assert.IsType<SelectNode>(result.Nodes[3]);
        Assert.Equal(["甲", "乙"], select.Options);
        Assert.Equal(0, select.SelectedIndex);
        var range = Assert.IsType<RangeNode>(result.Nodes[4]);
        Assert.Equal((0, 10, 1), (range.Min, range.Max, range.Step));
        Assert.Equal("https://example.com", Assert.IsType<HyperlinkNode>(result.Nodes[5]).Href);
    }

    [Fact]
    public void StandaloneInputKeepsItsInitialValue()
    {
        // 单独一个输入框时整块只有控件、没有文字：旧行为解析出一条空 TextResult。
        const string html = """
            <div class="lp-title">单独输入框</div><div class="lp-dump"><input id="lpctl-2" data-lp-ctl="lpctl-2" class="lp-control lp-textbox" type="text" value="姓名" /></div>
            """;

        var result = Assert.IsType<ControlResult>(Assert.Single(HtmlDumpParser.Parse(html, "单独输入框")));

        var box = Assert.IsType<TextBoxNode>(Assert.Single(result.Nodes));
        Assert.Equal("lpctl-2", box.ControlId);
        Assert.Equal("姓名", box.Text);
        Assert.False(box.IsMultiline);
    }

    [Fact]
    public void TextareaAndPasswordAreDistinguished()
    {
        const string html = """
            <div class="lp-dump"><textarea id="lpctl-1" data-lp-ctl="lpctl-1" class="lp-control lp-textarea">第一行
            第二行</textarea><input id="lpctl-2" data-lp-ctl="lpctl-2" class="lp-control lp-textbox" type="password" value="secret" /></div>
            """;

        var result = Assert.IsType<ControlResult>(Assert.Single(HtmlDumpParser.Parse(html, "表单")));

        var area = Assert.IsType<TextBoxNode>(result.Nodes[0]);
        Assert.True(area.IsMultiline);
        Assert.Contains("第二行", area.Text, StringComparison.Ordinal);
        var password = Assert.IsType<TextBoxNode>(result.Nodes[1]);
        Assert.True(password.IsPassword);
        Assert.Equal("secret", password.Text);
        Assert.NotEqual('\0', password.Mask);
    }

    [Fact]
    public void MultiSelectKeepsEverySelectedIndex()
    {
        // 多选列表的初值只能从 selected 属性还原，丢了它界面就只好空着。
        const string html = """
            <div class="lp-dump"><select id="lpctl-6" data-lp-ctl="lpctl-6" class="lp-control lp-select" multiple="multiple"><option value="0" selected="selected">红</option><option value="1">绿</option><option value="2" selected="selected">蓝</option></select></div>
            """;

        var result = Assert.IsType<ControlResult>(Assert.Single(HtmlDumpParser.Parse(html, "多选")));

        var multi = Assert.IsType<MultiSelectNode>(Assert.Single(result.Nodes));
        Assert.Equal(["红", "绿", "蓝"], multi.Options);
        Assert.Equal([0, 2], multi.SelectedIndexes);
    }

    [Fact]
    public void PlainHtmlStillUsesTextResult()
    {
        // 防回归：没有 data-lp-ctl 的块必须仍走原路径，别被控件分支吃掉。
        const string html = """<div class="lp-dump"><span class="lp-string">普通文本</span></div>""";

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));
        Assert.Equal("普通文本", item.Text);
    }

    [Fact]
    public void UnknownControlElementKeepsItsContent()
    {
        const string html = """
            <div class="lp-dump"><div data-lp-ctl="lpctl-9"><span class="lp-string">认不出的控件</span></div></div>
            """;

        var item = Assert.IsType<TextResult>(Assert.Single(HtmlDumpParser.Parse(html, "Dump")));
        Assert.Equal("认不出的控件", item.Text);
    }
}
