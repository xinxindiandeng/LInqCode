using System.Text;

namespace LINQPad.Controls;

/// <summary>
/// 表格单元格（参考实现的 <c>TableCell</c>）。
/// </summary>
/// <remarks>
/// 渲染成 <c>td</c> 还是 <c>th</c> 由所属行决定（表头行里的单元格是 <c>th</c>），
/// 也可以在构造时用 <c>isHeader</c> 直接钉死 —— 两者冲突时以行说了算，
/// 因为「整行都是表头」是表格语义，单格例外会把列对齐搞乱。
/// </remarks>
public class TableCell : Control
{
    /// <summary>单元格标签。</summary>
    public TableCell()
        : base("td")
    {
    }

    /// <summary>用子控件构造。</summary>
    public TableCell(params Control[] children)
        : base("td", children)
    {
    }

    /// <summary>用子控件序列构造。</summary>
    public TableCell(IEnumerable<Control> children)
        : base("td", children)
    {
    }

    /// <summary>用子控件构造，指定是否表头单元格。</summary>
    /// <param name="isHeader">是否渲染成 <c>th</c>。</param>
    /// <param name="children">子控件。</param>
    public TableCell(bool isHeader, params Control[] children)
        : base("td", children) => IsHeader = isHeader;

    /// <summary>用子控件序列构造，指定是否表头单元格。</summary>
    public TableCell(bool isHeader, IEnumerable<Control> children)
        : base("td", children) => IsHeader = isHeader;

    /// <summary>子控件。</summary>
    public ControlCollection Children => ChildControls;

    /// <summary>横向合并的列数；<c>0</c> 或 <c>1</c> 时不写该属性。</summary>
    public int ColSpan { get; set; }

    /// <summary>纵向合并的行数；<c>0</c> 或 <c>1</c> 时不写该属性。</summary>
    public int RowSpan { get; set; }

    /// <summary>是否渲染成 <c>th</c>。</summary>
    internal bool IsHeader { get; set; }

    /// <inheritdoc />
    protected override void RenderElement(StringBuilder builder)
    {
        var tag = IsHeader ? "th" : "td";
        builder.Append('<').Append(tag);
        RenderAttributesWithCommon(builder);
        builder.Append('>');
        RenderBody(builder);
        builder.Append("</").Append(tag).Append('>');
    }

    /// <inheritdoc />
    protected override void RenderAttributes(StringBuilder builder, HashSet<string> written)
    {
        if (ColSpan > 1 && written.Add("colspan"))
        {
            AppendAttribute(builder, "colspan", ColSpan);
        }

        if (RowSpan > 1 && written.Add("rowspan"))
        {
            AppendAttribute(builder, "rowspan", RowSpan);
        }
    }
}
