using LinqCode.Core.Results;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 嵌套折叠：折到第几层、占位长什么样、折不动时会不会把结果弄坏。
/// </summary>
/// <remarks>
/// 这一组的断言都盯着具体字节：折叠最容易「看起来生效」—— 画面上少了几行，
/// 可能是折了，也可能是 HTML 被整体重写成另一份排版（属性引号、空白一起变）。
/// 所以既断「该折的折了」，也断「不该动的连一个字节都不变」。
/// </remarks>
public sealed class ResultNestingTests
{
    /// <summary>一段三层嵌套的 Dump：订单 → 客户 → 地址。</summary>
    private const string NestedHtml = """
        <div class="lp-dump"><table class="lp-table" data-lp-name="订单"><tr><th>订单</th><th>Value</th></tr><tr><td class="lp-key">Id</td><td><span class="lp-number">1</span></td></tr><tr><td class="lp-key">客户</td><td><table class="lp-table" data-lp-name="客户"><tr><th>客户</th><th>Value</th></tr><tr><td class="lp-key">Name</td><td><span class="lp-string">张三</span></td></tr><tr><td class="lp-key">地址</td><td><table class="lp-table" data-lp-name="地址"><tr><th>地址</th><th>Value</th></tr><tr><td class="lp-key">City</td><td><span class="lp-string">成都</span></td></tr></table></td></tr></table></td></tr></table></div>
        """;

    [Fact]
    public void ShowAllReturnsTheSameString()
    {
        // 全部展开必须是恒等变换：重排一次的结果如果被重新序列化，
        // 「展开所有层级」会看起来像改动了什么（属性引号、空白的差异）。
        Assert.Same(NestedHtml, ResultNesting.Apply(NestedHtml, ResultNesting.ShowAll));
    }

    [Fact]
    public void Level0KeepsTopTableAndCollapsesEverythingNested()
    {
        var html = ResultNesting.Apply(NestedHtml, 0);

        // 顶层表格还在。
        Assert.Contains("data-lp-name=\"订单\"", html, StringComparison.Ordinal);
        Assert.Contains("Id", html, StringComparison.Ordinal);

        // 客户整块折成占位：类型来自 data-lp-name，{2} = 两行成员（Name / 地址）。
        Assert.Contains(
            "<span class=\"lp-collapsed\" data-lp-nest=\"1\">客户 {2}</span>",
            html,
            StringComparison.Ordinal);

        // 地址在第 2 层，跟着客户一起没了：折到 0 层不该漏出更深的结构。
        Assert.DoesNotContain("地址", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Level1KeepsTheFirstNestingLevelAndCollapsesTheSecond()
    {
        var html = ResultNesting.Apply(NestedHtml, 1);

        // 客户表展开了（能看到 Name），它里面的地址折成占位。
        Assert.Contains("张三", html, StringComparison.Ordinal);
        Assert.Contains(
            "<span class=\"lp-collapsed\" data-lp-nest=\"2\">地址 {1}</span>",
            html,
            StringComparison.Ordinal);
        Assert.DoesNotContain("成都", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Level2ShowsEverythingBecauseTheDumpIsOnlyThreeLevelsDeep()
    {
        var html = ResultNesting.Apply(NestedHtml, 2);

        // 最深一层是 2（地址），折到 2 层时没有任何东西该被折 —— 原串原样返回。
        Assert.Same(NestedHtml, html);
    }

    [Fact]
    public void DeepDumpIsCollapsedAtTheRequestedDepth()
    {
        // 比 4 层更深的结构：折到 4 层时第 5 层要折，第 4 层留着。
        var html = "<div class=\"lp-dump\">" + Wrap(6) + "</div>";
        var collapsed = ResultNesting.Apply(html, 4);

        Assert.Contains("data-lp-nest=\"5\"", collapsed, StringComparison.Ordinal);
        Assert.DoesNotContain("data-lp-nest=\"4\"", collapsed, StringComparison.Ordinal);
    }

    [Fact]
    public void SummaryFallsBackToHeaderTextWhenTypeAttributeIsMissing()
    {
        // 手写 / 老版本 HTML 没有 data-lp-name：表头第一格就是类型名。
        const string legacy = """
            <div class="lp-dump"><table class="lp-table"><tr><th>订单</th><th>Value</th></tr><tr><td>客户</td><td><table class="lp-table"><tr><th>客户</th><th>Value</th></tr><tr><td>Name</td><td>张三</td></tr></table></td></tr></table></div>
            """;

        var html = ResultNesting.Apply(legacy, 0);

        Assert.Contains("客户 {1}</span>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void MalformedHtmlComesBackUntouched()
    {
        // <br> 不闭合 = 不是良构 XML。折不了就原样交回去：
        // 一条菜单命令不该让结果区变成空白，也不该退化成另一份排版。
        const string broken = """
            <div class="lp-dump"><table class="lp-table"><tr><td>1<br></td></tr></table></div>
            """;

        Assert.Same(broken, ResultNesting.Apply(broken, 0));
    }

    [Fact]
    public void FlatDumpIsNotReserialized()
    {
        // 没有可折的东西时也必须原样返回：重新序列化会改写属性引号与空白，
        // 「折到 4 层」会看起来像改动了什么。
        const string flat = """
            <div class="lp-dump"><table class="lp-table" data-lp-name="Row"><tr><th>#</th><th>城市</th></tr><tr><td class="lp-type">1</td><td>成都</td></tr></table></div>
            """;

        Assert.Same(flat, ResultNesting.Apply(flat, 4));
    }

    [Fact]
    public void EscapedTextStaysEscaped()
    {
        // 占位只换结构，不碰正文：转义过的符号不能在折叠后被解码成裸 & / <。
        const string html = """
            <div class="lp-dump"><table class="lp-table" data-lp-name="订单"><tr><th>订单</th><th>Value</th></tr><tr><td>客户</td><td><table class="lp-table" data-lp-name="A&amp;B"><tr><th>A&amp;B</th><th>Value</th></tr><tr><td>x</td><td>&lt;tag&gt;</td></tr></table></td></tr></table></div>
            """;

        var collapsed = ResultNesting.Apply(html, 0);

        Assert.Contains("A&amp;B {1}", collapsed, StringComparison.Ordinal);
        Assert.DoesNotContain("<tag>", collapsed, StringComparison.Ordinal);
    }

    [Fact]
    public void LevelIsClampedToTheSupportedRange()
    {
        Assert.Equal(ResultNesting.ShowAll, ResultNesting.Clamp(-1));
        Assert.Equal(-1, ResultNesting.Clamp(-1));
        Assert.Equal(0, ResultNesting.Clamp(-9));
        Assert.Equal(4, ResultNesting.Clamp(9));
        Assert.Equal(2, ResultNesting.Clamp(2));
    }

    [Fact]
    public void EmptyHtmlIsHandled()
    {
        Assert.Equal(string.Empty, ResultNesting.Apply(null, 0));
        Assert.Equal(string.Empty, ResultNesting.Apply(string.Empty, 0));
    }

    [Fact]
    public void FoldWorksOnAnAlreadyParsedTree()
    {
        // 调用方（Arc 的结果解析器）本来就要解析一遍，折叠应当能直接落在那棵树上，
        // 不必把同一份 HTML 再解析一次。
        var document = System.Xml.Linq.XDocument.Parse("<lp-root>" + NestedHtml + "</lp-root>");

        var changed = ResultNesting.Fold(document.Root!, 0);

        Assert.True(changed);
        Assert.Contains("客户 {2}", document.Root!.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("成都", document.Root.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void FoldReturnsFalseWhenNothingIsCollapsed()
    {
        var document = System.Xml.Linq.XDocument.Parse("<lp-root>" + NestedHtml + "</lp-root>");

        // 折到 4 层时三层嵌套全都留着：没有改动就不该报告改动（否则上层会白重写一遍 HTML）。
        Assert.False(ResultNesting.Fold(document.Root!, 4));
        Assert.False(ResultNesting.Fold(document.Root!, ResultNesting.ShowAll));
    }

    [Fact]
    public void ExtremelyDeepWrapperDoesNotBlowTheStack()
    {
        // 畸形/恶意 HTML 可以套几千层 div：递归没有上限就是 StackOverflow，进程直接没，
        // 连 catch 都接不住。这里只要求「不抛、不崩」，折不动就原样保留。
        var html = new System.Text.StringBuilder();
        for (var level = 0; level < 2000; level++)
        {
            html.Append("<div class=\"lp-dump\">");
        }

        html.Append(NestedHtml);

        for (var level = 0; level < 2000; level++)
        {
            html.Append("</div>");
        }

        var result = ResultNesting.Apply(html.ToString(), 0);

        Assert.False(string.IsNullOrEmpty(result));
    }

    /// <summary>造一段 <paramref name="depth"/> 层表格互相套着的 Dump，每层一行。</summary>
    private static string Wrap(int depth)
    {
        var html = new System.Text.StringBuilder();
        for (var level = 0; level < depth; level++)
        {
            html.Append("<table class=\"lp-table\" data-lp-name=\"L")
                .Append(level)
                .Append("\"><tr><th>L")
                .Append(level)
                .Append("</th><th>Value</th></tr><tr><td>x</td><td>");
        }

        html.Append("leaf");

        for (var level = 0; level < depth; level++)
        {
            html.Append("</td></tr></table>");
        }

        return html.ToString();
    }
}
