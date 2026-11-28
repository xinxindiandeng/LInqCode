using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>书签状态机：切换/编号覆盖/清空/回绕导航，对应参考实现的 22 条书签命令。</summary>
public sealed class BookmarksTests
{
    [Fact]
    public void ToggleAddsThenRemovesSameLine()
    {
        var bookmarks = new Bookmarks();

        Assert.True(bookmarks.Toggle(10));
        Assert.True(bookmarks.Contains(10));

        Assert.False(bookmarks.Toggle(10));
        Assert.False(bookmarks.Contains(10));
        Assert.True(bookmarks.IsEmpty);
    }

    [Fact]
    public void SettingSlotReplacesOldPositionAndLineBookmark()
    {
        var bookmarks = new Bookmarks();
        bookmarks.Toggle(20);
        bookmarks.Set(3, 10);

        Assert.Equal(10, bookmarks.GetSlot(3));
        Assert.True(bookmarks.Contains(10));

        // 别处已有的无名书签不该被新编号书签连坐删掉。
        Assert.True(bookmarks.Contains(20));

        bookmarks.Set(3, 40);
        Assert.DoesNotContain(10, bookmarks.Lines);
        Assert.Equal(40, bookmarks.GetSlot(3));
    }

    [Fact]
    public void ToggleOnNumberedLineRemovesTheNumberedBookmark()
    {
        var bookmarks = new Bookmarks();
        bookmarks.Set(2, 10);

        Assert.False(bookmarks.Toggle(10));
        Assert.Null(bookmarks.GetSlot(2));
        Assert.True(bookmarks.IsEmpty);
    }

    [Fact]
    public void NextAndPreviousWrapAround()
    {
        var bookmarks = new Bookmarks();
        bookmarks.Toggle(10);
        bookmarks.Toggle(30);
        bookmarks.Set(1, 20);

        Assert.Equal(10, bookmarks.Lines[0]);
        Assert.Equal(20, bookmarks.Next(10));
        Assert.Equal(30, bookmarks.Next(20));
        Assert.Equal(10, bookmarks.Next(30));

        Assert.Equal(30, bookmarks.Previous(10));
        Assert.Equal(20, bookmarks.Previous(30));
        Assert.Equal(10, bookmarks.Previous(20));
    }

    [Fact]
    public void NextOnEmptyReturnsNull()
    {
        var bookmarks = new Bookmarks();

        Assert.Null(bookmarks.Next(1));
        Assert.Null(bookmarks.Previous(1));
    }

    [Fact]
    public void TrimDropsBookmarksPastDocumentEnd()
    {
        var bookmarks = new Bookmarks();
        bookmarks.Toggle(5);
        bookmarks.Set(2, 50);

        bookmarks.Trim(10);

        Assert.Equal(new[] { 5 }, bookmarks.Lines);
        Assert.Null(bookmarks.GetSlot(2));
    }

    [Fact]
    public void ClearRemovesEverything()
    {
        var bookmarks = new Bookmarks();
        bookmarks.Toggle(1);
        bookmarks.Set(9, 2);

        bookmarks.Clear();

        Assert.True(bookmarks.IsEmpty);
        Assert.Empty(bookmarks.Lines);
    }

    [Fact]
    public void SetRejectsSlotOutsideOneToNine()
    {
        var bookmarks = new Bookmarks();

        Assert.Throws<ArgumentOutOfRangeException>(() => bookmarks.Set(0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => bookmarks.Set(10, 1));
    }
}
