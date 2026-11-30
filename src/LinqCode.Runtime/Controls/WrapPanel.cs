using System.Text;

namespace LINQPad.Controls;

/// <summary>换行面板里子元素的显示方式（参考实现的 <c>WrapStyle</c>）。</summary>
public enum WrapStyle
{
    /// <summary>行内块：可以设宽高、会占一整块。</summary>
    InlineBlock = 0,

    /// <summary>行内：像文字一样排。</summary>
    Inline = 1,
}

/// <summary>流式换行面板（参考实现的 <c>WrapPanel</c>）：子元素按行排，排不下就折行。</summary>
/// <remarks>
/// 【子元素样式怎么下发】<see cref="WrapStyle"/> 与 <see cref="ChildVerticalAlign"/> 作用于**每一个子元素**，
/// 渲染时并到子元素自己的样式上（已有的不覆盖）。之所以不写成一条
/// <c>.lp-wrap &gt; *</c> 的 CSS 规则：嵌套面板时父子选择器会互相污染，
/// 而「逐个下发」在嵌套下依旧正确。
/// </remarks>
public class WrapPanel : Control
{
    private WrapStyle _wrapStyle = WrapStyle.InlineBlock;

    /// <summary>用子控件构造。</summary>
    public WrapPanel(params Control[] children)
        : base(children) => Apply(gap: null, WrapStyle.InlineBlock, childVerticalAlign: null);

    /// <summary>指定间距。</summary>
    public WrapPanel(string gap, params Control[] children)
        : base(children) => Apply(gap, WrapStyle.InlineBlock, childVerticalAlign: null);

    /// <summary>指定间距与子元素垂直对齐。</summary>
    public WrapPanel(string gap, string childVerticalAlign, params Control[] children)
        : base(children) => Apply(gap, WrapStyle.InlineBlock, childVerticalAlign);

    /// <summary>指定间距与子元素显示方式。</summary>
    public WrapPanel(string gap, WrapStyle childDisplayStyle, params Control[] children)
        : base(children) => Apply(gap, childDisplayStyle, childVerticalAlign: null);

    /// <summary>指定间距、子元素显示方式与垂直对齐。</summary>
    public WrapPanel(string gap, WrapStyle childDisplayStyle, string childVerticalAlign, params Control[] children)
        : base(children) => Apply(gap, childDisplayStyle, childVerticalAlign);

    /// <summary>用子控件序列构造。</summary>
    public WrapPanel(IEnumerable<Control> children, string gap, WrapStyle childDisplayStyle, string childVerticalAlign)
        : base(children) => Apply(gap, childDisplayStyle, childVerticalAlign);

    /// <summary>子元素的显示方式。</summary>
    public WrapStyle WrapStyle
    {
        get => _wrapStyle;
        set => _wrapStyle = value;
    }

    /// <summary>子元素的垂直对齐（CSS <c>vertical-align</c> 值）。</summary>
    public string ChildVerticalAlign { get; set; } = string.Empty;

    /// <summary>子元素之间的间距（CSS 值）。</summary>
    public string Gap
    {
        get => Styles["gap"] ?? string.Empty;
        set => Styles["gap"] = value;
    }

    /// <summary>子控件。</summary>
    public ControlCollection Children => ChildControls;

    /// <inheritdoc />
    protected override void RenderBody(StringBuilder builder)
    {
        var display = _wrapStyle == WrapStyle.Inline
            ? "inline"
            : "inline-block";

        foreach (var child in ChildControls)
        {
            if (child.Styles["display"] is null)
            {
                child.Styles["display"] = display;
            }

            if (ChildVerticalAlign.Length > 0 && child.Styles["vertical-align"] is null)
            {
                child.Styles["vertical-align"] = ChildVerticalAlign;
            }

            child.RenderInto(builder);
        }
    }

    private void Apply(string? gap, WrapStyle childDisplayStyle, string? childVerticalAlign)
    {
        Styles["display"] = "flex";
        Styles["flex-wrap"] = "wrap";
        _wrapStyle = childDisplayStyle;
        ChildVerticalAlign = childVerticalAlign ?? string.Empty;
        if (gap is { Length: > 0 } gapValue)
        {
            Gap = gapValue;
        }
    }
}
