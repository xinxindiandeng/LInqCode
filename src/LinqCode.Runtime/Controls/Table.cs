using System.Text;
using LINQPad.Controls.Core;

namespace LINQPad.Controls;

/// <summary>表格（参考实现的 <c>Table</c>）：行集合 + 三张可继承的样式表。</summary>
/// <remarks>
/// 【三张样式表怎么下发】<see cref="RowStyles"/> 并到每一行、<see cref="CellStyles"/> 并到每个单元格、
/// <see cref="HeaderStyles"/> 只并到表头行的单元格。合并规则是「已有的不覆盖」，
/// 所以单元格自己设过的值总是赢。
/// <para>
/// 【为什么在渲染时合并而不是在 Add 时】行可以从 <c>Rows</c> 里挪进挪出，
/// 渲染时算一次能保证「当前的表格配置」总对；在 Add 时算，挪出去再挪回来就丢了。
/// </para>
/// <para>
/// 【构造参数】参考实现那几个 <c>xxxStyle</c> 形参接受的是样式串（如 <c>padding:4px</c>），
/// 这里按「样式表」解析后并进对应的集合，写法和参考实现一致。
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var table = new Table { CssClass = "lp-table" };
/// table.Rows.Add(new TableRow(true, new TableCell("名称"), new TableCell("数量")));
/// table.Rows.Add(new TableRow(new TableCell("苹果"), new TableCell("3")));
/// table.Dump();
/// </code>
/// </example>
public class Table : Control
{
    /// <summary>空表格。</summary>
    public Table()
        : base("table")
    {
        CssClass = "lp-table";
        Rows = new ControlCollection<TableRow>();
        RowStyles = new StyleCollection();
        HeaderStyles = new StyleCollection();
        CellStyles = new StyleCollection();
    }

    /// <summary>指定是否去边框，以及单元格的间距、水平对齐、垂直对齐。</summary>
    public Table(bool noBorders, string cellPaddingStyle, string cellTextAlign, string cellVerticalAlign)
        : this()
    {
        Configure(noBorders, tableBorderStyle: null, cellBorderStyle: null, cellPaddingStyle, cellTextAlign, cellVerticalAlign);
    }

    /// <summary>指定表格边框、单元格边框，以及间距与对齐。</summary>
    public Table(
        string tableBorderStyle,
        string cellBorderStyle,
        string cellPaddingStyle,
        string cellTextAlign,
        string cellVerticalAlign)
        : this() =>
        Configure(noBorders: false, tableBorderStyle, cellBorderStyle, cellPaddingStyle, cellTextAlign, cellVerticalAlign);

    /// <summary>用初始行构造。</summary>
    public Table(
        IEnumerable<TableRow> rows,
        bool noBorders,
        string cellPaddingStyle,
        string cellTextAlign,
        string cellVerticalAlign)
        : this(noBorders, cellPaddingStyle, cellTextAlign, cellVerticalAlign) =>
        Rows.AddRange(rows);

    /// <summary>用初始行与完整边框配置构造。</summary>
    public Table(
        IEnumerable<TableRow> rows,
        string tableBorderStyle,
        string cellBorderStyle,
        string cellPaddingStyle,
        string cellTextAlign,
        string cellVerticalAlign)
        : this(tableBorderStyle, cellBorderStyle, cellPaddingStyle, cellTextAlign, cellVerticalAlign) =>
        Rows.AddRange(rows);

    /// <summary>行集合。</summary>
    public ControlCollection<TableRow> Rows { get; }

    /// <summary>并到每一行上的样式。</summary>
    public StyleCollection RowStyles { get; }

    /// <summary>并到表头行单元格上的样式。</summary>
    public StyleCollection HeaderStyles { get; }

    /// <summary>并到每个单元格上的样式。</summary>
    public StyleCollection CellStyles { get; }

    /// <summary>按行列取或换一个单元格。</summary>
    /// <param name="row">行下标。</param>
    /// <param name="column">列下标。</param>
    public TableCell this[int row, int column]
    {
        get => Rows[row].Cells[column];
        set => Rows[row].Cells[column] = value;
    }

    /// <inheritdoc />
    protected override void RenderBody(StringBuilder builder)
    {
        foreach (var row in Rows)
        {
            RowStyles.ApplyTo(row.Styles);
            foreach (var cell in row.Cells)
            {
                CellStyles.ApplyTo(cell.Styles);
                row.CellStyles.ApplyTo(cell.Styles);
                if (row.IsHeader)
                {
                    HeaderStyles.ApplyTo(cell.Styles);
                }
            }

            row.RenderInto(builder);
        }
    }

    private void Configure(
        bool noBorders,
        string? tableBorderStyle,
        string? cellBorderStyle,
        string cellPaddingStyle,
        string cellTextAlign,
        string cellVerticalAlign)
    {
        Styles["border-collapse"] = "collapse";

        if (!noBorders)
        {
            Apply(Styles, tableBorderStyle ?? "1px solid #d0d0d0");
        }

        Apply(CellStyles, cellBorderStyle ?? (noBorders ? string.Empty : "1px solid #d0d0d0"));
        Apply(CellStyles, cellPaddingStyle);
        Apply(CellStyles, cellTextAlign);
        Apply(CellStyles, cellVerticalAlign);
    }

    /// <summary>把 <c>padding:4px</c> 这种「属性:值」串拆开写进样式表。</summary>
    /// <remarks>
    /// 参考实现这四个参数收的就是样式串；解析失败（没有冒号）时整条忽略，
    /// 不抛异常 —— 样式写错的代价应当是「没生效」，而不是查询跑不完。
    /// </remarks>
    private static void Apply(Core.IStyleCollection target, string? declaration)
    {
        if (string.IsNullOrWhiteSpace(declaration))
        {
            return;
        }

        foreach (var part in declaration.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = part.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                continue;
            }

            target[part[..colon].Trim()] = part[(colon + 1)..].Trim();
        }
    }
}
