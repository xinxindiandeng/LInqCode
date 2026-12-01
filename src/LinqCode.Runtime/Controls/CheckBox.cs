using LinqCode.Abstractions.Results;

namespace LINQPad.Controls;

/// <summary>复选框（参考实现的 <c>CheckBox</c>）：勾上/取消时在脚本线程上跑回调。</summary>
/// <remarks>
/// 【结构是 <c>span &gt; input + label</c>，不是 <c>input</c> 本身】
/// 参考实现把「输入控件」与「说明控件」分成两个成员（<see cref="InputControl"/> /
/// <see cref="CaptionControl"/>），说明文字可以是任意控件（比如一段带格式的说明）。
/// 外层 span 挂 <c>data-lp-ctl</c>，事件回传时由结果区脚本往里找真正的 <c>input</c>。
/// <para>
/// 【<c>label for=</c> 而不是把 input 包进 label】两种都能点中，但 <c>for</c> 形式让
/// 「说明控件是任意控件」这条成立 —— 包起来的话 caption 必须能合法嵌在 label 里。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var check = new CheckBox("只看未发货", true, c =&gt; ("勾选=" + c.Checked).Dump());
/// check.Dump();
/// </code>
/// </example>
public class CheckBox : Control
{
    /// <summary>用说明文字构造。</summary>
    /// <param name="text">说明文字。</param>
    /// <param name="isChecked">初始是否勾选。</param>
    /// <param name="onClick">勾选状态变化时回调。</param>
    public CheckBox(string? text = null, bool isChecked = false, Action<CheckBox>? onClick = null)
        : this(new Label(text ?? string.Empty), isChecked, onClick)
    {
    }

    /// <summary>用任意说明控件构造。</summary>
    /// <param name="captionControl">说明控件（<c>Label</c> / <c>Span</c> / …）。</param>
    /// <param name="isChecked">初始是否勾选。</param>
    /// <param name="onClick">勾选状态变化时回调。</param>
    public CheckBox(Control? captionControl, bool isChecked = false, Action<CheckBox>? onClick = null)
        : base("span")
    {
        var outerId = EnsureRenderedId();
        InputControl = new Control("input");
        InputControl.HtmlElement["type"] = "checkbox";
        CaptionControl = captionControl ?? new Label(string.Empty);

        // label 的 for 必须指向 input 的 id，否则点文字不勾选 —— 这是最常见的「看起来能用其实半残」。
        if (outerId is not null)
        {
            InputControl.HtmlElement.ID = outerId + "-in";
            CaptionControl.HtmlElement["for"] = outerId + "-in";
        }

        ChildControls.Add(InputControl);
        ChildControls.Add(CaptionControl);
        Checked = isChecked;

        if (onClick is not null)
        {
            Click += (_, _) => onClick(this);
        }
    }

    /// <summary>真正的 <c>&lt;input type="checkbox"&gt;</c> 元素。</summary>
    public Control InputControl { get; }

    /// <summary>说明控件。</summary>
    public Control CaptionControl { get; private set; }

    /// <summary>是否勾选。</summary>
    public bool Checked
    {
        get => InputControl.HtmlElement["checked"] is not null;
        set
        {
            if (value)
            {
                InputControl.HtmlElement["checked"] = "checked";
            }
            else
            {
                // 空值等价于移除属性（HtmlElement.SetAttribute 的约定）。
                InputControl.HtmlElement.SetAttribute("checked", string.Empty);
            }
        }
    }

    /// <summary>说明文字。说明控件不是 <see cref="Label"/> 时读取会取它的纯文本、赋值会换成一个新 <see cref="Label"/>。</summary>
    public string Text
    {
        get => CaptionControl is Label label ? label.Text : CaptionControl.ToPlainText();
        set
        {
            var text = value ?? string.Empty;
            if (CaptionControl is Label label)
            {
                label.Text = text;
                return;
            }

            // 换掉说明控件时必须同步集合里的那一项，否则画面还是旧的、属性已经是新的。
            var replacement = new Label(text);
            if (EnsureRenderedId() is { } outerId)
            {
                replacement.HtmlElement["for"] = outerId + "-in";
            }

            var index = ChildControls.IndexOf(CaptionControl);
            CaptionControl = replacement;
            if (index >= 0)
            {
                ChildControls[index] = replacement;
            }
        }
    }

    /// <inheritdoc />
    internal override bool IsInteractive => true;

    /// <inheritdoc />
    internal override void ApplyEvent(ControlEvent controlEvent)
    {
        ArgumentNullException.ThrowIfNull(controlEvent);
        if (controlEvent.Kind != ControlEventKind.Checked)
        {
            base.ApplyEvent(controlEvent);
            return;
        }

        // 先同步状态再触发：回调里读 c.Checked 必须是用户刚点出来的那个值。
        Checked = controlEvent.Checked ?? !Checked;
        OnClick();
    }

    /// <inheritdoc />
    protected override string? AdditionalCssClass => "lp-checkbox";
}
