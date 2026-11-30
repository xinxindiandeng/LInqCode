namespace LINQPad.Controls;

/// <summary>标签（参考实现的 <c>Label</c>）：一段可被点选的说明文字。</summary>
public class Label : Control
{
    /// <summary>用文本构造。</summary>
    public Label(string text)
        : base("label", text)
    {
    }

    /// <summary>用子控件构造。</summary>
    public Label(params Control[] children)
        : base("label", children)
    {
    }

    /// <summary>用子控件序列构造。</summary>
    public Label(IEnumerable<Control> children)
        : base("label", children)
    {
    }

    /// <summary>标签文本。赋值会清掉已加的子控件。</summary>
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
}
