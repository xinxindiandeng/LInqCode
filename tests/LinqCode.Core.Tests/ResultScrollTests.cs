using LinqCode.Core.Results;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 结果滚动命令的换算契约。
/// </summary>
/// <remarks>
/// 这一层的价值全在「两个前端滚得一样远」：一旦有人把「一页」写成整屏，
/// 界面上的表现只是「翻页后总重复一行 / 总漏一行」，没人会当成 bug 来报。
/// </remarks>
public sealed class ResultScrollTests
{
    [Fact]
    public void LineScrollUsesTheSharedLineHeight()
    {
        var (dxDown, dyDown) = ResultScroll.Measure(ResultScrollAction.LineDown, viewportHeight: 400);
        var (_, dyUp) = ResultScroll.Measure(ResultScrollAction.LineUp, viewportHeight: 400);

        Assert.Equal(0, dxDown);
        Assert.Equal(ResultScroll.LineHeight, dyDown);
        Assert.Equal(-ResultScroll.LineHeight, dyUp);
    }

    [Fact]
    public void HorizontalScrollUsesTheSharedColumnWidth()
    {
        var (dxLeft, dyLeft) = ResultScroll.Measure(ResultScrollAction.Left, viewportHeight: 400);
        var (dxRight, _) = ResultScroll.Measure(ResultScrollAction.Right, viewportHeight: 400);

        Assert.Equal(-ResultScroll.ColumnWidth, dxLeft);
        Assert.Equal(ResultScroll.ColumnWidth, dxRight);
        Assert.Equal(0, dyLeft);
    }

    [Fact]
    public void HalfPageIsHalfTheViewport()
    {
        var (_, dy) = ResultScroll.Measure(ResultScrollAction.HalfPageDown, viewportHeight: 400);

        Assert.Equal(200, dy);
    }

    [Fact]
    public void PageKeepsOneLineOfOverlap()
    {
        // 整屏滚会丢掉接续点：上一屏的最后一行变成下一屏之外的内容，读的人要自己找。
        var (_, dy) = ResultScroll.Measure(ResultScrollAction.PageDown, viewportHeight: 400);

        Assert.Equal(400 - ResultScroll.LineHeight, dy);
    }

    [Fact]
    public void TinyViewportNeverReturnsZeroPage()
    {
        // 视口比一行还小时「一页 = viewport - 一行」会算出 0 或负数，滚不动也没反馈。
        var (_, dy) = ResultScroll.Measure(ResultScrollAction.PageDown, viewportHeight: 4);

        Assert.True(dy >= ResultScroll.LineHeight);
    }

    [Theory]
    [InlineData(ResultScrollAction.ToStart, false)]
    [InlineData(ResultScrollAction.ToEnd, true)]
    public void JumpActionsAreMarkedAsJumps(ResultScrollAction action, bool toEnd)
    {
        Assert.True(ResultScroll.IsJump(action, out var actual));
        Assert.Equal(toEnd, actual);
        // 终点位置只有宿主知道（scrollHeight / Extent.Height），这里不给假数字。
        Assert.Equal((0d, 0d), ResultScroll.Measure(action, viewportHeight: 400));
    }

    [Fact]
    public void NonJumpActionsAreNotMarkedAsJumps()
    {
        Assert.False(ResultScroll.IsJump(ResultScrollAction.PageDown, out _));
    }

    [Fact]
    public void JumpScriptsUseTheDocumentScrollTarget()
    {
        Assert.Equal("window.scrollTo(0,0);", ResultScroll.BuildScript(ResultScrollAction.ToStart));
        Assert.Equal(
            "window.scrollTo(0,document.documentElement.scrollHeight);",
            ResultScroll.BuildScript(ResultScrollAction.ToEnd));
        Assert.Equal(
            "window.scrollTo(0,document.documentElement.scrollHeight);",
            ResultScroll.ScrollToEndScript);
    }

    [Theory]
    [InlineData(ResultScrollAction.HalfPageDown)]
    [InlineData(ResultScrollAction.HalfPageUp)]
    [InlineData(ResultScrollAction.PageDown)]
    [InlineData(ResultScrollAction.PageUp)]
    public void HalfAndFullPageScriptsAskThePageForItsViewport(ResultScrollAction action)
    {
        var script = ResultScroll.BuildScript(action);

        // 窗口高度不等于文档可视高度（页签条、内边距都要扣掉），用窗口高度换算会多滚几十像素。
        Assert.Contains("window.innerHeight", script, StringComparison.Ordinal);
        Assert.StartsWith("window.scrollBy(0,", script, StringComparison.Ordinal);
    }

    [Fact]
    public void LineScriptsUseTheSharedConstants()
    {
        Assert.Equal("window.scrollBy(0,20);", ResultScroll.BuildScript(ResultScrollAction.LineDown));
        Assert.Equal("window.scrollBy(0,-20);", ResultScroll.BuildScript(ResultScrollAction.LineUp));
        Assert.Equal("window.scrollBy(-48,0);", ResultScroll.BuildScript(ResultScrollAction.Left));
        Assert.Equal("window.scrollBy(48,0);", ResultScroll.BuildScript(ResultScrollAction.Right));
    }

    [Fact]
    public void ApplyClampsAtBothEnds()
    {
        // 到底了再往下滚不该越界：越界后往回滚的第一下「没反应」，像是按键丢了。
        var atEnd = ResultScroll.Apply(ResultScrollAction.PageDown, 0, 980, 400, 0, 1000);
        Assert.Equal(1000, atEnd.Y);

        var atStart = ResultScroll.Apply(ResultScrollAction.PageUp, 0, 0, 400, 0, 1000);
        Assert.Equal(0, atStart.Y);
    }

    [Fact]
    public void ApplyMovesByTheMeasuredDelta()
    {
        var (x, y) = ResultScroll.Apply(ResultScrollAction.LineDown, 0, 100, 400, 0, 1000);

        Assert.Equal(0, x);
        Assert.Equal(100 + ResultScroll.LineHeight, y);
    }

    [Fact]
    public void ApplyJumpIgnoresTheCurrentOffset()
    {
        var start = ResultScroll.Apply(ResultScrollAction.ToStart, 12, 700, 400, 100, 1000);
        // 「到开头/末尾」只动垂直方向：横向位置是用户拖表拖出来的，不该被顺手复位。
        Assert.Equal(12, start.X);
        Assert.Equal(0, start.Y);

        var end = ResultScroll.Apply(ResultScrollAction.ToEnd, 0, 0, 400, 0, 1000);
        Assert.Equal(1000, end.Y);
    }

    [Fact]
    public void ApplyTreatsNegativeScrollableSpaceAsZero()
    {
        // 内容比视口短时 ScrollViewer 会报负值；不夹会让「滚到末尾」算出一个负数。
        var (_, y) = ResultScroll.Apply(ResultScrollAction.ToEnd, 0, 0, 400, 0, -50);

        Assert.Equal(0, y);
    }

    [Fact]
    public void MenuOrderCoversEveryDirection()
    {
        // 菜单是照着这张表生成的，少一项就等于少一条命令。
        Assert.Equal(10, ResultScroll.MenuOrder.Count);
        Assert.Equal(ResultScroll.MenuOrder.Count, ResultScroll.MenuOrder.Distinct().Count());
        Assert.Contains(ResultScrollAction.ToEnd, ResultScroll.MenuOrder);
    }

    [Fact]
    public void DescribeCoversEveryAction()
    {
        foreach (var action in Enum.GetValues<ResultScrollAction>())
        {
            var text = ResultScroll.Describe(action);
            Assert.False(string.IsNullOrWhiteSpace(text));
            // 没写 case 时会退成枚举名（PascalCase）：日志里出现 "LineUp" 就说明描述漏了。
            Assert.NotEqual(action.ToString(), text);
        }
    }

    [Fact]
    public void FindSourceIndexPicksTheLastBlockAtOrBeforeTheLine()
    {
        // 光标停在第 12 行：结果是第 5、9、20 行的 Dump 产出的，应定位到第 9 行那次输出。
        int?[] lines = [5, 9, 20];

        Assert.Equal(1, ResultScroll.FindSourceIndex(lines, 12));
    }

    [Fact]
    public void FindSourceIndexFallsBackToTheFirstKnownBlock()
    {
        // 光标在第 1 行（所有输出之前）：仍要滚到第一块有行号的结果，而不是末尾。
        int?[] lines = [null, null, 30, 40];

        Assert.Equal(2, ResultScroll.FindSourceIndex(lines, 1));
    }

    [Fact]
    public void FindSourceIndexReturnsMinusOneWhenNoBlockHasALine()
    {
        // 全部是 Console 之类没有调用行的块：调用方据此退回「滚到末尾」。
        Assert.Equal(-1, ResultScroll.FindSourceIndex([null, null], 10));
        Assert.Equal(-1, ResultScroll.FindSourceIndex([], 10));
    }
}
