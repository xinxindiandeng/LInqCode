using LinqCode.Abstractions.Results;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 结果区消息的解析：JS 发过来的字符串 → <see cref="ControlEvent"/>。
/// </summary>
/// <remarks>
/// 这一层是「浏览器 → 脚本」的第一道关，判错的表现是「点了没反应」或「值对不上」，
/// 都不会抛异常，所以每条载荷形态都得有用例钉住。
/// </remarks>
public sealed class ControlEventTests
{
    [Fact]
    public void ParsesClickEvent()
    {
        var parsed = ControlEvent.TryParse("""{"kind":"control","id":"lpctl-3","ev":"click"}""");

        Assert.NotNull(parsed);
        Assert.Equal("lpctl-3", parsed.ControlId);
        Assert.Equal(ControlEventKind.Click, parsed.Kind);
        Assert.Null(parsed.Text);
        Assert.Null(parsed.Checked);
    }

    [Fact]
    public void ParsesTextInputWithPayload()
    {
        var parsed = ControlEvent.TryParse(
            """{"kind":"control","id":"lpctl-4","ev":"textInput","text":"北岸书店"}""");

        Assert.NotNull(parsed);
        Assert.Equal(ControlEventKind.TextInput, parsed.Kind);
        Assert.Equal("北岸书店", parsed.Text);
    }

    [Fact]
    public void ParsesCheckedFlag()
    {
        var parsed = ControlEvent.TryParse("""{"kind":"control","id":"lpctl-5","ev":"checked","checked":true}""");

        Assert.NotNull(parsed);
        Assert.Equal(ControlEventKind.Checked, parsed.Kind);
        Assert.True(parsed.Checked);
    }

    [Fact]
    public void ParsesSelectionIndexes()
    {
        var parsed = ControlEvent.TryParse("""{"kind":"control","id":"lpctl-6","ev":"selection","sel":[0,2]}""");

        Assert.NotNull(parsed);
        Assert.Equal(ControlEventKind.Selection, parsed.Kind);
        Assert.Equal(new[] { 0, 2 }, parsed.SelectedIndexes);
    }

    [Fact]
    public void ParsesRangeNumber()
    {
        var parsed = ControlEvent.TryParse("""{"kind":"control","id":"lpctl-7","ev":"range","num":73}""");

        Assert.NotNull(parsed);
        Assert.Equal(ControlEventKind.Range, parsed.Kind);
        Assert.Equal(73, parsed.Numeric);
    }

    [Theory]
    [InlineData("chart")]      // 图表消息走另一条分支
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"kind":"control"}""")]                       // 缺 id
    [InlineData("""{"kind":"control","id":"x"}""")]              // 缺 ev
    [InlineData("""{"kind":"control","id":"x","ev":"nope"}""")]  // 不认识的事件名
    public void ReturnsNullForAnythingElse(string json) =>
        Assert.Null(ControlEvent.TryParse(json));

    [Fact]
    public void ReturnsNullForNullJson() => Assert.Null(ControlEvent.TryParse(null));

    [Fact]
    public void KindNamesMatchTheJavaScriptSide()
    {
        // JS 那边写的是 'textInput' / 'selection' / 'file'；解析按忽略大小写比较，
        // 这条用例钉的是「枚举名不要被改名成对不上的样子」。
        foreach (var name in new[] { "click", "textinput", "checked", "selection", "range", "submit", "file", "ready" })
        {
            var parsed = ControlEvent.TryParse($$"""{"kind":"control","id":"x","ev":"{{name}}"}""");
            Assert.NotNull(parsed);
        }
    }
}
