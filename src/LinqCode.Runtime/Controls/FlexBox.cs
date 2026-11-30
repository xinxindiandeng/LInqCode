namespace LINQPad.Controls;

/// <summary>弹性布局容器（参考实现的 <c>FlexBox</c>）：本质是 <c>display:flex</c> 的 <see cref="Div"/>。</summary>
/// <remarks>
/// 属性值都是 CSS 关键字，这里不做校验也不做枚举 —— 参考实现同样接受任意字符串，
/// 拼错的代价是浏览器忽略这一条，而不是抛异常。
/// </remarks>
/// <example>
/// <code>
/// var row = new FlexBox("row", "8px", new Label("姓名"), new Span("张三"));
/// row.Dump();
/// </code>
/// </example>
public class FlexBox : Div
{
    /// <summary>默认横向排列。</summary>
    public FlexBox(params Control[] children)
        : base(children) => Apply("row", gap: null, wrap: null);

    /// <summary>指定方向。</summary>
    public FlexBox(string direction, params Control[] children)
        : base(children) => Apply(direction, gap: null, wrap: null);

    /// <summary>指定方向与间距。</summary>
    public FlexBox(string direction, string gap, params Control[] children)
        : base(children) => Apply(direction, gap, wrap: null);

    /// <summary>指定方向、间距与换行。</summary>
    public FlexBox(string direction, string gap, string wrap, params Control[] children)
        : base(children) => Apply(direction, gap, wrap);

    /// <summary>用子控件序列构造。</summary>
    public FlexBox(IEnumerable<Control> children)
        : base(children) => Apply("row", gap: null, wrap: null);

    /// <summary>用子控件序列构造，指定方向。</summary>
    public FlexBox(string direction, IEnumerable<Control> children)
        : base(children) => Apply(direction, gap: null, wrap: null);

    /// <summary>用子控件序列构造，指定方向与间距。</summary>
    public FlexBox(string direction, string gap, IEnumerable<Control> children)
        : base(children) => Apply(direction, gap, wrap: null);

    /// <summary>用子控件序列构造，指定方向、间距与换行。</summary>
    public FlexBox(string direction, string gap, string wrap, IEnumerable<Control> children)
        : base(children) => Apply(direction, gap, wrap);

    /// <summary>主轴方向（<c>row</c> / <c>column</c> / …）。</summary>
    public string Direction
    {
        get => GetStyle("flex-direction");
        set => SetStyle("flex-direction", value);
    }

    /// <summary>换行策略（<c>nowrap</c> / <c>wrap</c>）。</summary>
    public string Wrap
    {
        get => GetStyle("flex-wrap");
        set => SetStyle("flex-wrap", value);
    }

    /// <summary>主轴对齐（<c>flex-start</c> / <c>space-between</c> / …）。</summary>
    public string Justify
    {
        get => GetStyle("justify-content");
        set => SetStyle("justify-content", value);
    }

    /// <summary>交叉轴对齐（<c>stretch</c> / <c>center</c> / …）。</summary>
    public string Align
    {
        get => GetStyle("align-items");
        set => SetStyle("align-items", value);
    }

    /// <summary>多行交叉轴对齐。</summary>
    public string AlignContent
    {
        get => GetStyle("align-content");
        set => SetStyle("align-content", value);
    }

    /// <summary>行、列间距。</summary>
    public string Gap
    {
        get => GetStyle("gap");
        set => SetStyle("gap", value);
    }

    /// <summary>行间距。</summary>
    public string RowGap
    {
        get => GetStyle("row-gap");
        set => SetStyle("row-gap", value);
    }

    /// <summary>列间距。</summary>
    public string ColumnGap
    {
        get => GetStyle("column-gap");
        set => SetStyle("column-gap", value);
    }

    private void Apply(string direction, string? gap, string? wrap)
    {
        SetStyle("display", "flex");
        SetStyle("flex-direction", direction);
        if (gap is { Length: > 0 } gapValue)
        {
            SetStyle("gap", gapValue);
        }

        if (wrap is { Length: > 0 } wrapValue)
        {
            SetStyle("flex-wrap", wrapValue);
        }
    }
}
