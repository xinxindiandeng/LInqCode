using LINQPad.Controls;
using LINQPad.Controls.Core;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 控件「行为」契约：集合变更、样式合并、布局下发 —— 渲染之外的、脚本更依赖的那一半。
/// </summary>
public sealed class ControlsBehaviourTests
{
    [Fact]
    public void AddRangeFiresTheChangingCallbackOnce()
    {
        var changes = 0;
        var collection = new ControlCollection<Control>(Array.Empty<Control>(), () => { }, () => changes++);

        collection.AddRange([new Span("甲"), new Span("乙"), new Span("丙")]);

        // 逐个 Add 会触发 3 次，宿主就重画 3 次；批量入口的意义就在这里。
        Assert.Equal(1, changes);
        Assert.Equal(3, collection.Count);
    }

    [Fact]
    public void AddRangeWithItselfDoesNotLoop()
    {
        var collection = new ControlCollection<Control>([new Span("甲")]);
        collection.AddRange(collection);

        Assert.Equal(2, collection.Count);
    }

    [Fact]
    public void RowsAddWithCellsCreatesAWholeRow()
    {
        var table = new Table();

        table.Rows.Add(new TableCell(new Span("甲")), new TableCell(new Span("乙")));

        var row = Assert.Single(table.Rows);
        Assert.Equal(2, row.Cells.Count);
    }

    [Fact]
    public void RowsAddWithHeaderFlagMarksTheRow()
    {
        var table = new Table();

        table.Rows.Add(true, new TableCell(new Span("表头")));

        var html = table.ToHtml();
        Assert.Contains("<th", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TableIndexerReadsAndReplacesCells()
    {
        var table = new Table();
        table.Rows.Add(new TableCell(new Span("甲")), new TableCell(new Span("乙")));

        Assert.Equal("甲", table[0, 0].ToPlainText());

        table[0, 1] = new TableCell(new Span("丙"));
        Assert.Equal("丙", table[0, 1].ToPlainText());
    }

    [Fact]
    public void StackPanelPutsDirectionInTheStyleAttribute()
    {
        var vertical = new StackPanel(false, "4px", new Span("甲"));
        var horizontal = new StackPanel(true, new Span("甲"));

        Assert.Contains("flex-direction:column", vertical.ToHtml(), StringComparison.Ordinal);
        Assert.Contains("gap:4px", vertical.ToHtml(), StringComparison.Ordinal);
        Assert.Contains("flex-direction:row", horizontal.ToHtml(), StringComparison.Ordinal);
    }

    [Fact]
    public void WrapPanelPushesDisplayDownToChildren()
    {
        var child = new Span("甲");
        var panel = new WrapPanel("6px", WrapStyle.Inline, "middle", child);

        var html = panel.ToHtml();

        // 子元素自己没设过 display，才由面板决定。
        Assert.Contains("display:inline;", html, StringComparison.Ordinal);
        Assert.Contains("vertical-align:middle", html, StringComparison.Ordinal);
    }

    [Fact]
    public void WrapPanelKeepsChildOwnDisplay()
    {
        var child = new Span("甲");
        child.Styles["display"] = "block";

        var panel = new WrapPanel("6px", WrapStyle.Inline, child);

        Assert.Contains("display:block", panel.ToHtml(), StringComparison.Ordinal);
        Assert.DoesNotContain("display:inline;", panel.ToHtml(), StringComparison.Ordinal);
    }

    [Fact]
    public void FieldSetRendersItsLegendBeforeChildren()
    {
        var field = new FieldSet("分组", new Span("内容"));

        var html = field.ToHtml();

        Assert.Contains("<fieldset", html, StringComparison.Ordinal);
        Assert.Contains("<legend", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("分组", StringComparison.Ordinal) < html.IndexOf("内容", StringComparison.Ordinal));
    }

    [Fact]
    public void IFrameRejectsRemotePagesButTakesInlineHtml()
    {
        var inline = new IFrame("<p>内联</p>", autoSize: false);
        Assert.Contains("srcdoc=", inline.ToHtml(), StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() => new IFrame(new Uri("https://example.com"), "100%", "200"));
    }

    [Fact]
    public void StylesKeepInsertionOrderSoOutputIsStable()
    {
        var span = new Span("甲");
        span.Styles["color"] = "red";
        span.Styles["font-weight"] = "600";

        var css = ((StyleCollection)span.Styles).ToCss();

        Assert.Equal("color:red;font-weight:600;", css);
    }

    [Fact]
    public void StyleCollectionTreatsCssNamesCaseInsensitively()
    {
        var styles = new StyleCollection();
        styles["color"] = "red";
        styles["COLOR"] = "blue";

        Assert.Equal(1, styles.Count);
        Assert.Equal("blue", styles["Color"]);
    }

    [Fact]
    public void SettingAnEmptyStyleRemovesIt()
    {
        var span = new Span("甲");
        span.Styles["width"] = "10px";
        span.Styles["width"] = string.Empty;

        Assert.Null(span.Styles["width"]);
    }

    [Fact]
    public void AddStyleReturnsTheSameInstanceForChaining()
    {
        var span = new Span("甲");
        var returned = span.AddStyle("color", "red").AddStyle("font-size", "12px");

        Assert.Same(span, returned);
        Assert.Contains("color:red", span.ToHtml(), StringComparison.Ordinal);
    }

    [Fact]
    public void JsonEncodeEscapesQuotesAndControlCharacters()
    {
        Assert.Equal("\"a\\\"b\"", Control.JsonEncode("a\"b"));
        Assert.Equal("\"a\\\\b\"", Control.JsonEncode("a\\b"));
        Assert.Equal("\"\\u0001\"", Control.JsonEncode("\u0001"));
    }

    [Fact]
    public void DomInteropOnAnUnrenderedElementFailsLoudly()
    {
        // 焦点与求值都要求页面上真有这个元素：没渲染过就没有 id，
        // 静默当成「元素是空的」会让脚本拿着假结果继续算下去。
        var span = new Span("甲");

        Assert.Throws<InvalidOperationException>(() => span.Focus());
        Assert.Throws<InvalidOperationException>(() => span.HtmlElement.Eval("1 + 1"));
    }
}
