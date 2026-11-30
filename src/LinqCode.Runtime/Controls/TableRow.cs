using System.Text;
using LINQPad.Controls.Core;

namespace LINQPad.Controls;

/// <summary>表格行（参考实现的 <c>TableRow</c>）：单元格的容器，本身也可有行级样式。</summary>
/// <remarks>
/// 【两种构造参数】<c>Control[]</c> 会按需包成 <see cref="TableCell"/>（传进来的已经是单元格就原样用），
/// <c>TableCell[]</c> 则要求调用方自己包好。前者方便，后者能表达「这一格的样式我先配好了」。
/// </remarks>
public class TableRow : Control
{
    /// <summary>空行。</summary>
    public TableRow()
        : base("tr")
    {
        Cells = new ControlCollection<TableCell>();
        CellStyles = new StyleCollection();
    }

    /// <summary>用子控件构造（非单元格会被包进一个单元格）。</summary>
    public TableRow(params Control[] children)
        : this() => AddCells(children, isHeader: false);

    /// <summary>用子控件构造，指定是否表头行。</summary>
    /// <param name="isHeader">是否表头行；是则单元格渲染成 <c>th</c>。</param>
    /// <param name="children">子控件。</param>
    public TableRow(bool isHeader, params Control[] children)
        : this()
    {
        IsHeader = isHeader;
        AddCells(children, isHeader);
    }

    /// <summary>用单元格数组构造。</summary>
    public TableRow(TableCell[] children)
        : this() => Cells.AddRange(children ?? throw new ArgumentNullException(nameof(children)));

    /// <summary>用子控件序列构造。</summary>
    public TableRow(IEnumerable<TableCell> children)
        : this() => Cells.AddRange(children ?? throw new ArgumentNullException(nameof(children)));

    /// <summary>用子控件序列构造，指定是否表头行。</summary>
    public TableRow(bool isHeader, IEnumerable<Control> children)
        : this()
    {
        IsHeader = isHeader;
        AddCells(children ?? throw new ArgumentNullException(nameof(children)), isHeader);
    }

    /// <summary>单元格集合。</summary>
    public ControlCollection<TableCell> Cells { get; }

    /// <summary>并到本行每个单元格上的样式（优先于 <c>Table.CellStyles</c>）。</summary>
    public StyleCollection CellStyles { get; }

    /// <summary>是否表头行；为真时单元格渲染成 <c>th</c>。</summary>
    internal bool IsHeader { get; set; }

    /// <inheritdoc />
    protected override void RenderBody(StringBuilder builder)
    {
        foreach (var cell in Cells)
        {
            cell.IsHeader = IsHeader;
            cell.RenderInto(builder);
        }
    }

    private void AddCells(IEnumerable<Control> children, bool isHeader)
    {
        foreach (var child in children)
        {
            var cell = child as TableCell ?? new TableCell(child);
            cell.IsHeader = isHeader;
            Cells.Add(cell);
        }
    }
}
