namespace LINQPad.Controls;

/// <summary>行内容器（参考实现的 <c>Span</c>）。</summary>
/// <remarks>
/// 构造参数是 <c>Control[]</c> 的派生类按 <c>params</c> 声明：参考实现里
/// <c>new Span(label, textBox)</c> 这种写法是常态，若只留数组形参就得每次写 <c>new[] { … }</c>。
/// </remarks>
/// <example>
/// <code>
/// new Span("总计：", new Span("42")).Dump();
/// </code>
/// </example>
public class Span : Control
{
    /// <summary>用子控件构造。</summary>
    public Span(params Control[] children)
        : base("span", children)
    {
    }

    /// <summary>用子控件序列构造。</summary>
    public Span(IEnumerable<Control> children)
        : base("span", children)
    {
    }

    /// <summary>用一段纯文本构造（会被转义）。</summary>
    public Span(string text)
        : base("span", text)
    {
    }

    /// <summary>子控件。</summary>
    public ControlCollection Children => ChildControls;

    /// <summary>内部文本。赋值会清掉已加的子控件 —— 两者是同一个位置，同时存在没有意义。</summary>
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

    /// <summary>用一段 HTML 构造（内容原样输出）。</summary>
    /// <param name="innerHtml">原样输出的内部 HTML。</param>
    public static Span FromInnerHtml(string innerHtml)
    {
        var span = new Span();
        span.HtmlElement.InnerHtml = innerHtml ?? string.Empty;
        return span;
    }
}
