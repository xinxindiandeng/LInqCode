using LINQPad;
using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 兼容层契约：<c>LINQPad</c> 命名空间下的脚本 API 长什么样、输出什么块。
/// </summary>
/// <remarks>
/// 「旧 .linq 拿来就能跑」这件事靠两半：类型在 <c>LINQPad</c> 命名空间里（编译期），
/// 以及它们的输出真的落进结果区（运行期）。这里两半都断言 ——
/// 只改命名空间而不改输出，脚本能编译但屏幕上是空白，那种「绿」没有意义。
/// </remarks>
public sealed class ScriptCompatibilityTests
{
    private static List<ResultChunk> Capture(Action action)
    {
        var chunks = new List<ResultChunk>();
        var writer = new ResultsWriter("query-compat", chunks.Add);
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
    public void ScriptApiLivesInTheLinqPadNamespace()
    {
        // 旧脚本第一行几乎必然是 using LINQPad; —— 命名空间对不上就是 CS0246。
        Assert.Equal("LINQPad", typeof(Util).Namespace);
        Assert.Equal("LINQPad", typeof(DumpContainer).Namespace);
        Assert.Equal("LINQPad", typeof(DumpOptions).Namespace);
    }

    [Fact]
    public void HighlightWrapsTheValueInAStyledSpan()
    {
        var chunks = Capture(() => Util.Highlight("重点").Dump());

        var chunk = Assert.Single(chunks);
        Assert.Contains("background:#ffe066", chunk.Html, StringComparison.Ordinal);
        Assert.Contains("重点", chunk.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void HighlightIfLeavesTheValueAloneWhenTheConditionIsFalse()
    {
        var chunks = Capture(() => Util.HighlightIf(false, "普通文本").Dump());

        var chunk = Assert.Single(chunks);
        Assert.DoesNotContain("background:#ffe066", chunk.Html, StringComparison.Ordinal);
        Assert.Contains("普通文本", chunk.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void MetatextAndMarkdownProduceTheirOwnBlocks()
    {
        var chunks = Capture(() =>
        {
            Util.Metatext("说明").Dump();
            Util.Markdown("## 结论\n\n- 第一\n- 第二").Dump();
        });

        Assert.Equal(2, chunks.Count);
        Assert.Contains("lp-metatext", chunks[0].Html, StringComparison.Ordinal);
        Assert.Contains("<h2 class=\"lp-md-h\">结论</h2>", chunks[1].Html, StringComparison.Ordinal);
        Assert.Contains("<li>第一</li>", chunks[1].Html, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkdownEscapesMarkupInsteadOfExecutingIt()
    {
        var chunks = Capture(() => Util.Markdown("普通段落 <script>alert(1)</script>").Dump());

        var chunk = Assert.Single(chunks);
        Assert.Contains("&lt;script&gt;", chunk.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", chunk.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void WithHeadingPutsTheHeadingAboveTheValue()
    {
        var chunks = Capture(() => Util.WithHeading(42, "订单数").Dump());

        var chunk = Assert.Single(chunks);
        Assert.NotNull(chunk.Html);
        var heading = chunk.Html.IndexOf("订单数", StringComparison.Ordinal);
        var value = chunk.Html.IndexOf("42", StringComparison.Ordinal);
        Assert.True(heading >= 0 && value > heading, chunk.Html);
    }

    [Fact]
    public void DumpContainerReusesOneSlotAcrossRefreshes()
    {
        var chunks = Capture(() =>
        {
            var panel = new DumpContainer("准备中");
            panel.Dump("进度");
            panel.Content = "完成";
        });

        Assert.Equal(2, chunks.Count);
        Assert.Equal(chunks[0].Slot, chunks[1].Slot);
        Assert.NotNull(chunks[0].Slot);
        // 序号必须递增：槽位替换靠「后到的赢」，同号会让顺序变得不可判。
        Assert.True(chunks[1].Sequence > chunks[0].Sequence);
        Assert.Contains("完成", chunks[1].Html, StringComparison.Ordinal);
    }

    [Fact]
    public void DumpContainerStaysSilentUntilItIsDumped()
    {
        // 先构造、算完再 Dump 是常见写法：中途赋值不该在结果区留下痕迹。
        var chunks = Capture(() =>
        {
            var panel = new DumpContainer();
            panel.Content = 1;
            panel.Content = 2;
        });

        Assert.Empty(chunks);
    }

    [Fact]
    public void DumpContainerAppendKeepsTheEarlierContent()
    {
        var chunks = Capture(() =>
        {
            var panel = new DumpContainer("第一段");
            panel.Dump();
            panel.AppendContent("第二段");
        });

        var last = chunks[^1];
        Assert.NotNull(last.Html);
        Assert.Contains("第一段", last.Html, StringComparison.Ordinal);
        Assert.Contains("第二段", last.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void DumpWithCollapseToRendersACollapsibleBlock()
    {
        var chunks = Capture(() => new[] { 1, 2, 3 }.Dump("明细", toDataGrid: null, withKey: null,
            collapseTo: 0, vertical: null, extraCss: null, options: null));

        var chunk = Assert.Single(chunks);
        Assert.Contains("<details", chunk.Html, StringComparison.Ordinal);
        Assert.Contains("明细", chunk.Html, StringComparison.Ordinal);
        // 标题已经进了 summary，块标题位再放一份就是同一句话出现两遍。
        Assert.Null(chunk.Title);
    }

    [Fact]
    public void DumpOptionsApplyColorsToTheWrapper()
    {
        var chunks = Capture(() => 99.Dump("异常行", toDataGrid: null, withKey: null, collapseTo: 1,
            vertical: null, extraCss: null, options: new DumpOptions { BackgroundColor = "#fde7e9" }));

        var chunk = Assert.Single(chunks);
        Assert.Contains("background:#fde7e9", chunk.Html, StringComparison.Ordinal);
        Assert.Equal("异常行", chunk.Title);
    }
}
