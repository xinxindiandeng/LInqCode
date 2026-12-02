using LinqCode.Abstractions.Results;
using LinqCode.UI.Results;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>
/// WPF 结果区「只追加新增块」的判定：判错就会丢块、重复块或漏换占位块。
/// </summary>
/// <remarks>
/// 这里不碰 WebView（单测里起不来），只钉住纯判定函数 <see cref="ResultsView.CanAppend"/>。
/// 真正的 DOM 追加在整页重建与流式追加之间共用 <c>AppendChunkHtml</c>，由图表 HTML 测试覆盖。
/// </remarks>
public sealed class ResultsViewAppendTests
{
    private static ResultChunk Chunk(long sequence, string text, string? slot = null) => new(
        "query-1",
        sequence,
        ResultPayloadKind.Text,
        null,
        text,
        null,
        null,
        DateTimeOffset.Now,
        Slot: slot);

    [Fact]
    public void AppendsOnlyWhenRenderedIsAPrefixOfCurrent()
    {
        var first = Chunk(1, "第一块");
        var second = Chunk(2, "第二块");

        Assert.True(ResultsView.CanAppend(
            [first],
            [first, second],
            documentMode: true,
            themeMatches: true,
            nestingMatches: true,
            out var appended));

        Assert.Equal(1, appended);
    }

    [Fact]
    public void RejectsWhenRenderedPrefixDiffers()
    {
        var first = Chunk(1, "第一块");
        var replaced = Chunk(1, "第一块", slot: "slot-1");

        // 同序号但换了实例（例如占位块被替换）：值相等也不行，必须按引用判断。
        Assert.False(ResultsView.CanAppend(
            [first],
            [replaced, Chunk(2, "第二块")],
            documentMode: true,
            themeMatches: true,
            nestingMatches: true,
            out _));
    }

    [Fact]
    public void RejectsNewChunkThatReplacesASlot()
    {
        var first = Chunk(1, "第一块");

        Assert.False(ResultsView.CanAppend(
            [first],
            [first, Chunk(2, "替换占位块", slot: "slot-2")],
            documentMode: true,
            themeMatches: true,
            nestingMatches: true,
            out _));
    }

    [Fact]
    public void RejectsEmptyOrShrinkingDocuments()
    {
        var first = Chunk(1, "第一块");
        var second = Chunk(2, "第二块");

        // 空页面带着「正在运行/暂无结果」占位符，首块只能整页渲染。
        Assert.False(ResultsView.CanAppend([], [first], true, true, true, out _));

        // 块变少说明结果被替换/裁剪，前 N 块的引用也保不住。
        Assert.False(ResultsView.CanAppend([first, second], [first], true, true, true, out _));
    }

    [Fact]
    public void RejectsWhenThemeOrNestingChanged()
    {
        var first = Chunk(1, "第一块");

        Assert.False(ResultsView.CanAppend([first], [first, Chunk(2, "第二块")], true, themeMatches: false, nestingMatches: true, out _));
        Assert.False(ResultsView.CanAppend([first], [first, Chunk(2, "第二块")], true, themeMatches: true, nestingMatches: false, out _));
        Assert.False(ResultsView.CanAppend([first], [first, Chunk(2, "第二块")], documentMode: false, true, true, out _));
    }
}
