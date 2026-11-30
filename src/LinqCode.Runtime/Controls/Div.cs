namespace LINQPad.Controls;

/// <summary>块级容器（参考实现的 <c>Div</c>），带一组尺寸快捷属性。</summary>
/// <remarks>
/// 尺寸属性写的是 CSS 值（<c>320px</c> / <c>50%</c> / <c>12em</c>），不是数字 ——
/// 参考实现同样直接落到样式上，别指望它会帮你补 <c>px</c>。
/// <para>
/// 底层就是 <c>Control.Styles</c>：<c>div.Width = "320px"</c> 与 <c>div.Styles["width"] = "320px"</c>
/// 是同一条路，所以两者混用不会出现「设了没生效」。
/// </para>
/// </remarks>
public class Div : Control
{
    /// <summary>用子控件构造。</summary>
    public Div(params Control[] children)
        : base("div", children)
    {
    }

    /// <summary>用子控件序列构造。</summary>
    public Div(IEnumerable<Control> children)
        : base("div", children)
    {
    }

    /// <summary>用一段纯文本构造（会被转义）。</summary>
    public Div(string text)
        : base("div", text)
    {
    }

    /// <summary>子控件。</summary>
    public ControlCollection Children => ChildControls;

    /// <summary>内部文本。赋值会清掉已加的子控件。</summary>
    public string Text
    {
        get => InnerText;
        set
        {
            ChildControls.Clear();
            HtmlElement.InnerHtml = null;
            InnerText = value ?? string.Empty;
        }
    }

    /// <summary>宽度（CSS 值）。</summary>
    public string Width
    {
        get => GetStyle("width");
        set => SetStyle("width", value);
    }

    /// <summary>高度（CSS 值）。</summary>
    public string Height
    {
        get => GetStyle("height");
        set => SetStyle("height", value);
    }

    /// <summary>最小高度（CSS 值）。</summary>
    public string MinHeight
    {
        get => GetStyle("min-height");
        set => SetStyle("min-height", value);
    }

    /// <summary>最大高度（CSS 值）。</summary>
    public string MaxHeight
    {
        get => GetStyle("max-height");
        set => SetStyle("max-height", value);
    }

    /// <summary>最小宽度（CSS 值）。</summary>
    public string MinWidth
    {
        get => GetStyle("min-width");
        set => SetStyle("min-width", value);
    }

    /// <summary>最大宽度（CSS 值）。</summary>
    public string MaxWidth
    {
        get => GetStyle("max-width");
        set => SetStyle("max-width", value);
    }

    /// <summary>读一条内联样式（派生类也用得上）。</summary>
    protected string GetStyle(string name) => Styles[name] ?? string.Empty;

    /// <summary>写一条内联样式。</summary>
    protected void SetStyle(string name, string value) => Styles[name] = value;

    /// <summary>用一段 HTML 构造（内容原样输出）。</summary>
    /// <param name="innerHtml">原样输出的内部 HTML。</param>
    public static Div FromInnerHtml(string innerHtml)
    {
        var div = new Div();
        div.HtmlElement.InnerHtml = innerHtml ?? string.Empty;
        return div;
    }
}
