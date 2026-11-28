using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>多光标状态机：加下一处/加全部/撤最后一处，以及批量替换与退格删除的偏移计算。</summary>
public sealed class MultiSelectionTests
{
    private const string Code = "var foo = foo + foo; // foo";

    [Fact]
    public void BeginRejectsEmptySelection()
    {
        var multi = new MultiSelection();

        Assert.False(multi.Begin(new TextMatch(0, 0)));
        Assert.False(multi.IsActive);
        Assert.Empty(multi.Ranges);
    }

    [Fact]
    public void AddNextWalksForwardThenStops()
    {
        var multi = new MultiSelection();
        multi.Begin(new TextMatch(4, 3));

        Assert.True(multi.AddNext(Code));
        Assert.Equal(10, multi.Ranges[1].Offset);
        Assert.True(multi.AddNext(Code));
        Assert.Equal(16, multi.Ranges[2].Offset);
        Assert.True(multi.AddNext(Code));
        Assert.Equal(24, multi.Ranges[3].Offset);

        // 四处 foo 全部选中后不再有新的位置。
        Assert.False(multi.AddNext(Code));
        Assert.Equal(4, multi.Ranges.Count);
    }

    [Fact]
    public void AddNextWrapsAroundToEarlierMatches()
    {
        var multi = new MultiSelection();
        multi.Begin(new TextMatch(24, 3));

        Assert.True(multi.AddNext(Code));
        Assert.Equal(4, multi.Ranges[1].Offset);
    }

    [Fact]
    public void MatchIsCaseSensitiveAndWholeWord()
    {
        var multi = new MultiSelection();
        multi.Begin(new TextMatch(4, 3));

        // FooBar 不算等长匹配，Foo 大小写不同也不算。
        Assert.False(multi.AddNext("var Foo = FooBar;"));
    }

    [Fact]
    public void AddAllCollectsEveryMatch()
    {
        var multi = new MultiSelection();
        multi.Begin(new TextMatch(4, 3));
        multi.AddAll(Code);

        Assert.Equal(new[] { 4, 10, 16, 24 }, multi.Ranges.Select(range => range.Offset));
    }

    [Fact]
    public void RemoveLastCollapsesBackToSingleSelection()
    {
        var multi = new MultiSelection();
        multi.Begin(new TextMatch(4, 3));
        multi.AddNext(Code);
        Assert.True(multi.IsActive);

        Assert.False(multi.RemoveLast());
        Assert.False(multi.IsActive);
        Assert.Single(multi.Ranges);
    }

    [Fact]
    public void ApplyReplaceRewritesEveryRangeAndReturnsCarets()
    {
        var text = "a b a";
        var ranges = new[] { new TextMatch(0, 1), new TextMatch(4, 1) };

        var (updated, carets) = MultiSelection.ApplyReplace(text, ranges, "xy");

        Assert.Equal("xy b xy", updated);
        Assert.Equal(new[] { 2, 7 }, carets.Select(caret => caret.Offset));
        Assert.All(carets, caret => Assert.Equal(0, caret.Length));
    }

    [Fact]
    public void ApplyDeleteHandlesSelectionsAndCaretsInBothDirections()
    {
        var text = "abcd";

        // 两处光标：退格吃掉前面一个字符，向前删除吃掉后面一个字符。
        var (back, _) = MultiSelection.ApplyDelete(text, [new TextMatch(1, 0), new TextMatch(3, 0)]);
        Assert.Equal("bd", back);

        var (forward, _) = MultiSelection.ApplyDelete(
            text,
            [new TextMatch(1, 0), new TextMatch(3, 0)],
            forward: true);
        Assert.Equal("ac", forward);

        // 有选区时整段删掉，不再按光标扩一字符。
        var (ranges, _) = MultiSelection.ApplyDelete("ab", [new TextMatch(0, 2)]);
        Assert.Equal(string.Empty, ranges);

        // 文档开头的退格什么也不该删。
        var (headless, _) = MultiSelection.ApplyDelete("ab", [new TextMatch(0, 0)]);
        Assert.Equal("ab", headless);
    }

    [Fact]
    public void ApplyReplaceIgnoresOutOfRangeRanges()
    {
        var (updated, carets) = MultiSelection.ApplyReplace("abc", [new TextMatch(99, 2)], "x");

        Assert.Equal("abc", updated);
        Assert.Empty(carets);
    }
}
