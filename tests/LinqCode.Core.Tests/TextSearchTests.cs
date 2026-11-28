using LinqCode.Core.Text;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>
/// 查找/替换引擎的行为契约。两个前端共用这一份实现，所以这里把"绕回、全字匹配、
/// 正则非法、零长匹配、替换计数"这些边界全部钉死——界面层只负责把结果变成选区。
/// </summary>
public sealed class TextSearchTests
{
    [Fact]
    public void FindAllIsCaseInsensitiveByDefault()
    {
        var matches = TextSearch.FindAll("Foo foo FOO", "foo");

        Assert.Equal(3, matches.Count);
        Assert.Equal([0, 4, 8], matches.Select(m => m.Offset).ToArray());
        Assert.All(matches, m => Assert.Equal(3, m.Length));
    }

    [Fact]
    public void FindAllRespectsMatchCase()
    {
        var matches = TextSearch.FindAll("Foo foo FOO", "foo", new TextSearchOptions(MatchCase: true));

        Assert.Single(matches);
        Assert.Equal(4, matches[0].Offset);
    }

    [Fact]
    public void FindAllSkipsPartialWordsWhenWholeWordIsOn()
    {
        var matches = TextSearch.FindAll(
            "int count; counted = count;",
            "count",
            new TextSearchOptions(WholeWord: true));

        Assert.Equal(2, matches.Count);
        Assert.Equal(4, matches[0].Offset);
        Assert.Equal(21, matches[1].Offset);
    }

    [Fact]
    public void FindAllHandlesChineseWholeWord()
    {
        // 汉字算字：整段命中才算命中，"表格" 与 "表格化" 是两个词。
        var matches = TextSearch.FindAll("表格 与 表格化", "表格", new TextSearchOptions(WholeWord: true));

        Assert.Single(matches);
        Assert.Equal(0, matches[0].Offset);
    }

    [Fact]
    public void FindAllDoesNotOverlap()
    {
        var matches = TextSearch.FindAll("aaaa", "aa");

        Assert.Equal(2, matches.Count);
        Assert.Equal([0, 2], matches.Select(m => m.Offset).ToArray());
    }

    [Fact]
    public void FindNextAdvancesPastCurrentMatch()
    {
        const string text = "var a = 1; var b = 2;";
        var first = TextSearch.FindNext(text, 0, "var");
        Assert.NotNull(first);
        Assert.Equal(0, first.Value.Offset);

        var second = TextSearch.FindNext(text, first.Value.End, "var");
        Assert.NotNull(second);
        Assert.Equal(11, second.Value.Offset);
    }

    [Fact]
    public void FindNextWrapsAroundAtEnd()
    {
        const string text = "var a = 1; var b = 2;";
        var match = TextSearch.FindNext(text, text.Length, "var");

        Assert.NotNull(match);
        Assert.Equal(0, match.Value.Offset);
    }

    [Fact]
    public void FindNextReturnsNullWithoutWrap()
    {
        Assert.Null(TextSearch.FindNext("var a = 1;", 5, "var", default, forward: true, wrap: false));
    }

    [Fact]
    public void FindPreviousIsStrictlyBeforeCaret()
    {
        const string text = "var a = 1; var b = 2;";
        var match = TextSearch.FindNext(text, 11, "var", default, forward: false);

        Assert.NotNull(match);
        Assert.Equal(0, match.Value.Offset);
    }

    [Fact]
    public void FindPreviousWrapsToLastMatch()
    {
        const string text = "var a = 1; var b = 2;";
        var match = TextSearch.FindNext(text, 0, "var", default, forward: false);

        Assert.NotNull(match);
        Assert.Equal(11, match.Value.Offset);
    }

    [Fact]
    public void InvalidRegexYieldsNoMatchesInsteadOfThrowing()
    {
        var matches = TextSearch.FindAll("abc", "(abc", new TextSearchOptions(UseRegex: true));

        Assert.Empty(matches);
    }

    [Fact]
    public void RegexModeSkipsZeroLengthMatches()
    {
        // "x*" 在每两个字符之间都能零长命中；不跳过的话循环会原地打转。
        var matches = TextSearch.FindAll("ab", "x*", new TextSearchOptions(UseRegex: true));

        Assert.Empty(matches);
    }

    [Fact]
    public void RegexModeUsesGroups()
    {
        var matches = TextSearch.FindAll("a1 b22 c333", "[a-z]\\d+", new TextSearchOptions(UseRegex: true));

        Assert.Equal(3, matches.Count);
        Assert.Equal(3, matches[1].Length);
    }

    [Fact]
    public void ReplaceAllReturnsCountAndNewText()
    {
        var result = TextSearch.ReplaceAll("foo Foo food", "foo", "bar");

        Assert.Equal(3, result.Count);
        // food 里的 foo 也会被换掉——查找不区分全字匹配时这是正确行为。
        Assert.Equal("bar bar bard", result.Text);
    }

    [Fact]
    public void ReplaceAllWithWholeWordKeepsLongerIdentifiers()
    {
        var result = TextSearch.ReplaceAll(
            "foo Foo food",
            "foo",
            "bar",
            new TextSearchOptions(WholeWord: true, MatchCase: true));

        Assert.Equal(1, result.Count);
        Assert.Equal("bar Foo food", result.Text);
    }

    [Fact]
    public void ReplaceAllWithoutMatchesKeepsTextInstance()
    {
        const string text = "abc";
        var result = TextSearch.ReplaceAll(text, "zzz", "y");

        Assert.Equal(0, result.Count);
        Assert.Same(text, result.Text);
    }

    [Fact]
    public void ReplaceOneSplicesSingleMatch()
    {
        var replaced = TextSearch.ReplaceOne("var a = 1;", new TextMatch(4, 1), "b");

        Assert.Equal("var b = 1;", replaced);
    }

    [Fact]
    public void ReplaceOneRejectsStaleMatch()
    {
        // 文档被改过、偏移已经越界：原样返回，调用方据此重新查找。
        const string text = "abc";
        Assert.Same(text, TextSearch.ReplaceOne(text, new TextMatch(2, 5), "x"));
    }

    [Fact]
    public void EmptyQueryMatchesNothing()
    {
        Assert.Empty(TextSearch.FindAll("abc", string.Empty));
        Assert.Null(TextSearch.FindNext("abc", 0, null));
        Assert.Equal(0, TextSearch.ReplaceAll("abc", " ", string.Empty).Count);
    }
}
