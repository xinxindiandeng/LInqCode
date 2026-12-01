using LinqCode.Abstractions.Results;

namespace LINQPad.Controls;

/// <summary>多行文本框（参考实现的 <c>TextArea</c>）：文本放在元素内容里而不是 <c>value</c>。</summary>
/// <remarks>
/// 【<c>TextArea</c> 与 <c>TextBox</c> 的内容位置不同】<c>&lt;textarea&gt;</c> 的内容是它的
/// 子文本节点，写进 <c>value</c> 属性不会显示；<c>&lt;input&gt;</c> 反过来。
/// 这是两者唯一需要分开实现的地方，事件与回调形状完全一致。
/// </remarks>
/// <example>
/// <code>
/// var area = new TextArea("第 1 行", columns: 40, t =&gt; t.Text.Split('\n').Length.Dump());
/// area.Dump();
/// </code>
/// </example>
public class TextArea : Control
{
    /// <summary>用初始文本、列数与输入回调构造。</summary>
    /// <param name="initialText">初始文本。</param>
    /// <param name="columns">可见列数（渲染成 <c>cols</c>）。</param>
    /// <param name="onTextInput">输入回调。</param>
    public TextArea(string? initialText = null, int columns = 40, Action<TextArea>? onTextInput = null)
        : base("textarea")
    {
        Text = initialText ?? string.Empty;
        Cols = columns;
        if (onTextInput is not null)
        {
            TextInput += (_, _) => onTextInput(this);
        }
    }

    /// <summary>文本变化（逐键）。</summary>
    public event EventHandler? TextInput;

    /// <summary>框内文本。</summary>
    public string Text
    {
        get => InnerText;
        set
        {
            // 用户可能先设了 InnerHtml；两者是同一个位置，设文本就要把标记让出去。
            HtmlElement.InnerHtml = null;
            ChildControls.Clear();
            InnerText = value ?? string.Empty;
        }
    }

    /// <summary>可见列数。</summary>
    public int Cols
    {
        get => int.TryParse(HtmlElement["cols"], out var value) ? value : 0;
        set => HtmlElement["cols"] = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>可见行数；<see langword="null"/> 表示交给浏览器（配合 <see cref="AutoHeight"/> 用）。</summary>
    public int? Rows
    {
        get => int.TryParse(HtmlElement["rows"], out var value) ? value : null;
        set
        {
            if (value is { } rows)
            {
                HtmlElement["rows"] = rows.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return;
            }

            HtmlElement.SetAttribute("rows", string.Empty);
        }
    }

    /// <summary>按内容自动撑高（参考实现的语义：关掉 <c>rows</c> 并让高度随内容走）。</summary>
    public bool AutoHeight
    {
        get => HtmlElement["data-lp-autoheight"] is not null;
        set
        {
            if (value)
            {
                HtmlElement["data-lp-autoheight"] = "1";
                HtmlElement.SetAttribute("rows", string.Empty);
            }
            else
            {
                HtmlElement.SetAttribute("data-lp-autoheight", string.Empty);
            }
        }
    }

    /// <summary>是否启用拼写检查。</summary>
    public bool SpellCheck
    {
        get => HtmlElement["spellcheck"] is not "false";
        set => HtmlElement["spellcheck"] = value ? "true" : "false";
    }

    /// <summary>CSS 宽度。</summary>
    public string? Width
    {
        get => Styles["width"];
        set => SetStyle("width", value);
    }

    /// <summary>CSS 高度。</summary>
    public string? Height
    {
        get => Styles["height"];
        set => SetStyle("height", value);
    }

    /// <summary>全选文本。</summary>
    /// <remarks>与 <see cref="Control.Focus"/> 同一条反向通道（结果区执行 <c>el.select()</c>）。</remarks>
    public void SelectAll() => LinqCode.Runtime.Controls.ControlInterop.SendOrDefault(
        new ControlCommand(ControlCommandKind.SelectAll, RequireRenderedId("TextArea.SelectAll()")),
        "TextArea.SelectAll()");

    /// <summary>按内容重算高度。</summary>
    /// <remarks>浏览器会自动处理；这里什么都不用做，保留方法是为了让旧脚本编译通过。</remarks>
    public void UpdateHeight()
    {
    }

    /// <inheritdoc />
    internal override bool IsInteractive => true;

    /// <inheritdoc />
    internal override bool HasHandlers => base.HasHandlers || TextInput is not null;

    /// <inheritdoc />
    protected override string? AdditionalCssClass => "lp-textarea";

    /// <inheritdoc />
    internal override void ApplyEvent(ControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);
        if (controlEvent.Kind != ControlEventKind.TextInput)
        {
            base.ApplyEvent(controlEvent);
            return;
        }

        Text = controlEvent.Text ?? string.Empty;
        TextInput?.Invoke(this, EventArgs.Empty);
    }

    private void SetStyle(string name, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            Styles.Remove(name);
            return;
        }

        Styles[name] = value;
    }
}
