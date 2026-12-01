using LinqCode.Abstractions.Results;

namespace LINQPad.Controls;

/// <summary>单行文本框（参考实现的 <c>TextBox</c>）：每次输入都在脚本线程上跑回调。</summary>
/// <remarks>
/// 【<c>Text</c> 走 <c>value</c> 属性而不是元素内容】<c>&lt;input&gt;</c> 没有内容模型，
/// 写进标签之间的一切都会被浏览器丢掉。参考实现的 <c>TextBox.Text</c> 也是同一个来源。
/// <para>
/// 【为什么每次按键都回传】参考实现的 <c>TextInput</c> 就是逐键触发的（不是 <c>change</c>）。
/// 用它做「输入即过滤」的脚本很常见，改成失焦才触发会让这类脚本体感完全变样。
/// 代价是每次按键一条消息 —— 文本很短，RPC 开销可以忽略。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var box = new TextBox("初始值", "240", t =&gt; t.Text.Length.Dump());
/// box.Dump();
/// </code>
/// </example>
public class TextBox : Control
{
    /// <summary>用初始文本、宽度与输入回调构造。</summary>
    /// <param name="initialText">初始文本。</param>
    /// <param name="width">CSS 宽度（如 <c>240</c> / <c>12em</c>）；<see langword="null"/> 表示用默认宽度。</param>
    /// <param name="onTextInput">输入回调。</param>
    public TextBox(string? initialText = null, string? width = null, Action<TextBox>? onTextInput = null)
        : base("input")
    {
        HtmlElement["type"] = "text";
        Text = initialText ?? string.Empty;
        Width = width;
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
        get => HtmlElement["value"] ?? string.Empty;
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                HtmlElement.SetAttribute("value", string.Empty);
                return;
            }

            HtmlElement["value"] = value;
        }
    }

    /// <summary>为空时显示的提示文字。</summary>
    public string? Placeholder
    {
        get => HtmlElement["placeholder"];
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                HtmlElement.SetAttribute("placeholder", string.Empty);
                return;
            }

            HtmlElement["placeholder"] = value;
        }
    }

    /// <summary>CSS 宽度；<see langword="null"/> 表示不设（用浏览器默认）。</summary>
    public string? Width
    {
        get => Styles["width"];
        set
        {
            if (string.IsNullOrEmpty(value))
            {
                Styles.Remove("width");
                return;
            }

            Styles["width"] = value;
        }
    }

    /// <summary>全选文本。</summary>
    /// <remarks>
    /// 与 <see cref="Control.Focus"/> 同一条反向通道：交给结果区执行 <c>el.select()</c>。
    /// 全选失败（没人接管结果区）不抛 —— 选区没了不影响脚本继续跑。
    /// </remarks>
    public void SelectAll() => LinqCode.Runtime.Controls.ControlInterop.SendOrDefault(
        new ControlCommand(ControlCommandKind.SelectAll, RequireRenderedId("TextBox.SelectAll()")),
        "TextBox.SelectAll()");

    /// <inheritdoc />
    internal override bool IsInteractive => true;

    /// <inheritdoc />
    internal override bool HasHandlers => base.HasHandlers || TextInput is not null;

    /// <inheritdoc />
    protected override string? AdditionalCssClass => "lp-textbox";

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
        OnTextInput();
    }

    /// <summary>触发 <see cref="TextInput"/>。</summary>
    protected void OnTextInput() => TextInput?.Invoke(this, EventArgs.Empty);
}
