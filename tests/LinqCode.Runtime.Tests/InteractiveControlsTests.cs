using LinqCode.Abstractions.Results;
using LinqCode.Runtime.Controls;
using LINQPad.Controls;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 交互控件的渲染与状态同步：HTML 长什么样、事件回来之后属性变没变。
/// </summary>
/// <remarks>
/// 【为什么用调度器而不是直接调内部方法】<c>ApplyEvent</c> 是 internal，
/// 但更重要的是「宿主投递 → 调度器排队 → 事件应用」这条链是真实路径：
/// 绕过它测出来的「属性会变」在真实环境里可能根本不触发。
/// </remarks>
public sealed class InteractiveControlsTests
{
    [Fact]
    public void ButtonRendersAsNativeButton()
    {
        var html = new Button("查询").ToHtml();

        Assert.Contains("<button", html, StringComparison.Ordinal);
        Assert.Contains("type=\"button\"", html, StringComparison.Ordinal);
        Assert.Contains("data-lp-ctl=\"lpctl-", html, StringComparison.Ordinal);
        Assert.Contains(">查询</button>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void DisabledButtonRendersDisabledAttribute()
    {
        var button = new Button("查询") { Enabled = false };
        var html = button.ToHtml();

        Assert.Contains("disabled=\"disabled\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-disabled=\"true\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckBoxRendersInputAndLinkedLabel()
    {
        var checkbox = new CheckBox("只看未发货", isChecked: true);
        var html = checkbox.ToHtml();

        Assert.Contains("type=\"checkbox\"", html, StringComparison.Ordinal);
        Assert.Contains("checked=\"checked\"", html, StringComparison.Ordinal);
        Assert.Contains("只看未发货", html, StringComparison.Ordinal);

        // label 的 for 必须指到 input 的 id，否则点文字不勾选。
        var inputId = checkbox.InputControl.HtmlElement.ID;
        Assert.NotNull(inputId);
        Assert.Contains($"for=\"{inputId}\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void RadioButtonRendersTypeAndGroupName()
    {
        var radio = new RadioButton("排序", "按金额");
        var html = radio.ToHtml();

        Assert.Contains("type=\"radio\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"排序\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TextBoxRendersValuePlaceholderAndWidth()
    {
        var box = new TextBox("初始", "240") { Placeholder = "请输入" };
        var html = box.ToHtml();

        Assert.Contains("type=\"text\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"初始\"", html, StringComparison.Ordinal);
        Assert.Contains("placeholder=\"请输入\"", html, StringComparison.Ordinal);
        Assert.Contains("width:240", html, StringComparison.Ordinal);
    }

    [Fact]
    public void PasswordBoxRendersTypePassword() =>
        Assert.Contains("type=\"password\"", new PasswordBox().ToHtml(), StringComparison.Ordinal);

    [Fact]
    public void TextAreaPutsTextInElementBody()
    {
        var area = new TextArea("第一行", columns: 30);
        var html = area.ToHtml();

        Assert.Contains("<textarea", html, StringComparison.Ordinal);
        Assert.Contains("cols=\"30\"", html, StringComparison.Ordinal);
        Assert.Contains(">第一行</textarea>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectBoxRendersOptionsAndSelection()
    {
        var box = new SelectBox(new[] { "北京", "上海", "广州" }, 1);
        var html = box.ToHtml();

        Assert.Contains("<option value=\"0\"", html, StringComparison.Ordinal);
        Assert.Contains("<option value=\"1\" selected", html, StringComparison.Ordinal);
        Assert.Contains("广州", html, StringComparison.Ordinal);
        Assert.Equal("上海", box.SelectedOption);
    }

    [Fact]
    public void MultiSelectBoxRendersMultipleAttribute()
    {
        var box = new SelectBox(SelectBoxKind.MultiSelectListBox, new[] { "甲", "乙" });
        Assert.Contains("multiple=\"multiple\"", box.ToHtml(), StringComparison.Ordinal);
    }

    [Fact]
    public void RangeControlClampsValueToRange()
    {
        var slider = new RangeControl(10, 20, 99);

        // 越界的初始值被夹回上界：浏览器只约束拖动范围，不管脚本设的值。
        Assert.Equal(20, slider.Value);
        Assert.Contains("value=\"20\"", slider.ToHtml(), StringComparison.Ordinal);
    }

    [Fact]
    public void FilePickerRendersTypeFile() =>
        Assert.Contains("type=\"file\"", new FilePicker().ToHtml(), StringComparison.Ordinal);

    [Fact]
    public void TextInputEventUpdatesTextBoxBeforeHandlerRuns()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var box = new TextBox();
        string? seen = null;
        box.TextInput += (_, _) => seen = box.Text;
        dispatcher.Attach(box);

        dispatcher.Post(new ControlEvent(box.HtmlElement.ID!, ControlEventKind.TextInput, Text: "北岸"));
        dispatcher.Drain();

        // 先同步再触发：回调里读到的必须是用户刚输入的值。
        Assert.Equal("北岸", seen);
        Assert.Equal("北岸", box.Text);
    }

    [Fact]
    public void CheckedEventFlipsCheckBoxAndRaisesClick()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var checkbox = new CheckBox("勾我");
        var clicks = 0;
        checkbox.Click += (_, _) => clicks++;
        dispatcher.Attach(checkbox);

        dispatcher.Post(new ControlEvent(checkbox.HtmlElement.ID!, ControlEventKind.Checked, Checked: true));
        dispatcher.Drain();

        Assert.True(checkbox.Checked);
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void SelectionEventUpdatesSelectedIndexes()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var box = new SelectBox(SelectBoxKind.MultiSelectListBox, new[] { "甲", "乙", "丙" });
        int[]? seen = null;
        box.SelectionChanged += (_, _) => seen = box.SelectedIndexes;
        dispatcher.Attach(box);

        dispatcher.Post(new ControlEvent(box.HtmlElement.ID!, ControlEventKind.Selection, SelectedIndexes: [0, 2]));
        dispatcher.Drain();

        Assert.Equal(new[] { 0, 2 }, seen);
        Assert.Equal("甲,丙", string.Join(',', box.SelectedOptions));
    }

    [Fact]
    public void RangeEventUpdatesValue()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var slider = new RangeControl(0, 100, 0);
        var seen = -1;
        slider.ValueInput += (_, _) => seen = slider.Value;
        dispatcher.Attach(slider);

        dispatcher.Post(new ControlEvent(slider.HtmlElement.ID!, ControlEventKind.Range, Numeric: 42));
        dispatcher.Drain();

        Assert.Equal(42, seen);
    }

    [Fact]
    public void FileEventUpdatesText()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var picker = new FilePicker();
        string? seen = null;
        picker.TextInput += (_, _) => seen = picker.Text;
        dispatcher.Attach(picker);

        dispatcher.Post(new ControlEvent(picker.HtmlElement.ID!, ControlEventKind.File, Text: "订单.csv"));
        dispatcher.Drain();

        Assert.Equal("订单.csv", seen);
    }

    [Fact]
    public void SameControlRenderedTwiceKeepsTheSameId()
    {
        var button = new Button("查询");
        var first = button.ToHtml();
        var second = button.ToHtml();

        // id 复用：否则页面上会有两块元素，只有后一块能收到事件，前一块点了没反应。
        var id = button.HtmlElement.ID;
        Assert.NotNull(id);
        Assert.Contains($"data-lp-ctl=\"{id}\"", first, StringComparison.Ordinal);
        Assert.Contains($"data-lp-ctl=\"{id}\"", second, StringComparison.Ordinal);
    }

    [Fact]
    public void NestedButtonInsideDivIsStillRegistered()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        var button = new Button("点我", _ => { });
        var panel = new Div(new Span("说明："), button);

        // 子控件走 RenderInto（不经 ToHtml），那条路也必须登记 ——
        // 否则嵌在 Div 里的按钮永远点不动，而这是最常见的一种写法。
        string html;
        using (dispatcher.Use())
        {
            html = panel.ToHtml();
        }

        var buttonId = button.HtmlElement.ID;
        Assert.NotNull(buttonId);
        Assert.Contains($"data-lp-ctl=\"{buttonId}\"", html, StringComparison.Ordinal);
        Assert.True(dispatcher.Post(new ControlEvent(buttonId, ControlEventKind.Click)));
    }

    [Fact]
    public void HyperlinkWithCallbackBecomesClickable()
    {
        using var dispatcher = new ScriptDispatcher("q1");
        Hyperlink? clicked = null;
        var link = new Hyperlink("点我", l => clicked = l);

        string html;
        using (dispatcher.Use())
        {
            html = link.ToHtml();
        }

        // 没有处理器时不输出 data-lp-ctl（否则每次点击都发一条没人收的消息）；
        // 带回调时必须有，否则点了不会回来。
        var id = link.HtmlElement.ID;
        Assert.NotNull(id);
        Assert.Contains($"data-lp-ctl=\"{id}\"", html, StringComparison.Ordinal);
        Assert.Contains("cursor:pointer", html, StringComparison.Ordinal);

        Assert.True(dispatcher.Post(new ControlEvent(id, ControlEventKind.Click)));
        dispatcher.Drain();
        Assert.Same(link, clicked);
    }

    [Fact]
    public void PlainHyperlinkDoesNotAdvertiseItselfAsAControl()
    {
        var html = new Hyperlink("外链", "https://example.com").ToHtml();

        Assert.Contains("href=\"https://example.com\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-lp-ctl", html, StringComparison.Ordinal);
    }
}
