using System.Text;

namespace LINQPad.Controls;

/// <summary>单向堆叠面板（参考实现的 <c>StackPanel</c>）：横向或纵向依次排开。</summary>
/// <remarks>
/// 与 <see cref="FlexBox"/> 的区别只在默认值：面板默认不换行、不拉伸子元素，
/// 摆出来就是「一列」或「一行」。需要精确控制对齐时用 <c>FlexBox</c>。
/// </remarks>
public class StackPanel : Control
{
    /// <summary>用默认方向（纵向）建一个空面板，子控件随后从 <see cref="Children"/> 加。</summary>
    /// <remarks>
    /// 参考实现里 <c>new StackPanel()</c> 是最常见写法（先建容器再 <c>Children.Add</c>）；
    /// 少了它，脚本里那句会落到 <c>StackPanel(bool, params Control[])</c> 上，
    /// 报 CS1503「无法从 Control 转换为 bool」—— 一个与真实意图毫无关系的错误。
    /// </remarks>
    public StackPanel()
        : this(horizontal: false)
    {
    }

    /// <summary>只给子控件：纵向排列（参考实现的默认方向）。</summary>
    public StackPanel(params Control[] children)
        : base(children) => Apply(horizontal: false, gap: null);

    /// <summary>只给子控件序列：纵向排列。</summary>
    public StackPanel(IEnumerable<Control> children)
        : base(children) => Apply(horizontal: false, gap: null);

    /// <summary>用方向与子控件构造。</summary>
    /// <param name="horizontal">是否横向排列。</param>
    /// <param name="children">子控件。</param>
    public StackPanel(bool horizontal, params Control[] children)
        : base(children) => Apply(horizontal, gap: null);

    /// <summary>用方向、间距与子控件构造。</summary>
    public StackPanel(bool horizontal, string gap, params Control[] children)
        : base(children) => Apply(horizontal, gap);

    /// <summary>用方向、子控件序列与间距构造。</summary>
    public StackPanel(bool horizontal, IEnumerable<Control> children, string gap)
        : base(children) => Apply(horizontal, gap);

    /// <summary>是否横向排列。</summary>
    public bool Horizontal { get; set; }

    /// <summary>子元素之间的间距（CSS 值）。</summary>
    public string Gap
    {
        get => Styles["gap"] ?? string.Empty;
        set => Styles["gap"] = value;
    }

    /// <summary>子控件。</summary>
    public ControlCollection Children => ChildControls;

    private void Apply(bool horizontal, string? gap)
    {
        Horizontal = horizontal;
        Styles["display"] = "flex";
        Styles["flex-direction"] = horizontal ? "row" : "column";
        if (gap is { Length: > 0 } gapValue)
        {
            Gap = gapValue;
        }
    }
}

/// <summary>分组框的标题（参考实现的 <c>Legend</c>）。</summary>
public class Legend : Control
{
    /// <summary>用文本构造。</summary>
    public Legend(string text)
        : base("legend", text)
    {
    }

    /// <summary>用子控件构造。</summary>
    public Legend(params Control[] children)
        : base("legend", children)
    {
    }

    /// <summary>用子控件序列构造。</summary>
    public Legend(IEnumerable<Control> children)
        : base("legend", children)
    {
    }

    /// <summary>标题文本。</summary>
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

/// <summary>分组框（参考实现的 <c>FieldSet</c>）：带标题的一圈边框。</summary>
public class FieldSet : Control
{
    /// <summary>用标题文本与子控件构造。</summary>
    public FieldSet(string legendText, params Control[] children)
        : this(new Legend(legendText ?? string.Empty), (IEnumerable<Control>)children)
    {
    }

    /// <summary>用标题文本与子控件序列构造。</summary>
    public FieldSet(string legendText, IEnumerable<Control> children)
        : this(new Legend(legendText ?? string.Empty), children)
    {
    }

    /// <summary>用标题控件与子控件构造。</summary>
    public FieldSet(Legend legend, params Control[] children)
        : this(legend, (IEnumerable<Control>)children)
    {
    }

    /// <summary>用标题控件与子控件序列构造。</summary>
    public FieldSet(Legend legend, IEnumerable<Control> children)
        : base("fieldset", children) => Legend = legend;

    /// <summary>标题文本；赋值会替换掉 <see cref="Legend"/>。</summary>
    public string LegendText
    {
        get => Legend.Text;
        set => Legend.Text = value ?? string.Empty;
    }

    /// <summary>标题控件。</summary>
    public Legend Legend { get; }

    /// <summary>子控件。</summary>
    public ControlCollection Children => ChildControls;

    /// <inheritdoc />
    protected override void RenderBody(StringBuilder builder)
    {
        Legend.RenderInto(builder);
        base.RenderBody(builder);
    }
}
