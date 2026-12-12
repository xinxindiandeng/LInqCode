using LINQPad.Controls;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 控件的纯文本形态：CLI 的 text 输出、剪贴板的文本兜底、WebView 崩溃后的降级面板都靠它。
/// </summary>
/// <remarks>
/// 【为什么单独钉住】控件树拼文本的老实现只看每个控件自己的 <c>InnerText</c>：
/// <c>Literal</c> 的正文在 innerHTML、<c>SelectBox</c> 的选项在子元素、<c>Table</c> 的单元格
/// 是 <c>TableCell</c> 的孩子 —— 这些位置全是空的，于是整块内容在文本侧直接消失。
/// 实测：修之前 <c>new Table()</c> 与 <c>new StackPanel()</c> 的 <c>Text</c> 都是空串。
/// </remarks>
public sealed class ControlTextTests
{
    [Fact]
    public void LiteralKeepsItsInnerHtmlText()
    {
        var literal = new Literal("<b>粗体</b>");

        Assert.Equal("粗体", literal.ToPlainText());
    }

    [Fact]
    public void TableCellsAreVisibleAsText()
    {
        var table = new Table();
        table.Rows.Add(new TableRow(new TableCell(new Literal("Ada")), new TableCell(new Literal("36"))));

        var text = table.ToPlainText();

        Assert.Contains("Ada", text, StringComparison.Ordinal);
        Assert.Contains("36", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectBoxListsItsOptions()
    {
        var select = new SelectBox(new[] { "甲", "乙" });

        var text = select.ToPlainText();

        Assert.Contains("甲", text, StringComparison.Ordinal);
        Assert.Contains("乙", text, StringComparison.Ordinal);
    }

    [Fact]
    public void StackPanelSupportsEmptyAndChildrenOnlyConstructors()
    {
        // 参考实现里 `new StackPanel()` + Children.Add 与 `new StackPanel(a, b)` 都是常见写法；
        // 缺了这两个重载，脚本会落到 `StackPanel(bool, params Control[])` 上报 CS1503。
        var empty = new StackPanel();
        empty.Children.Add(new Literal("子1"));

        var pair = new StackPanel(new Literal("x"), new Literal("y"));

        Assert.Contains("子1", empty.ToPlainText(), StringComparison.Ordinal);
        Assert.Contains("x", pair.ToPlainText(), StringComparison.Ordinal);
        Assert.Contains("y", pair.ToPlainText(), StringComparison.Ordinal);
    }

    [Fact]
    public void ButtonTextStillComesFromInnerText()
    {
        // 老的精确路径仍然优先：能直接拼出来的不需要再渲染一遍 HTML。
        var button = new Button("按钮", _ => { });

        Assert.Equal("按钮", button.ToPlainText());
    }
}
