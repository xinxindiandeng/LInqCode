namespace LINQPad.Controls;

/// <summary>控件集合上的便捷扩展（参考实现的 <c>ControlExtensions</c>）。</summary>
/// <remarks>
/// 【为什么「加一行」挂在 Rows 上】参考实现允许直接往行集合里塞单元格：
/// <c>table.Rows.Add(new TableCell(…), new TableCell(…))</c> 会自动包成一整行。
/// 少了这组扩展，同一件事要写两行（先建行再加），而这是表格脚本里出现频率最高的写法。
/// <para>
/// 它们是真扩展方法：调用点写的是 <c>table.Rows.Add(…)</c>，和参考实现一致，不需要 <c>ControlExtensions.Add(…)</c>。
/// </para>
/// </remarks>
public static class ControlExtensions
{
    /// <summary>往行集合里加一行，单元格由给定子控件构成。</summary>
    /// <param name="row">行集合。</param>
    /// <param name="children">该行的单元格内容。</param>
    public static void Add(this ControlCollection<TableRow> row, params Control[] children)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.Add(new TableRow(children ?? throw new ArgumentNullException(nameof(children))));
    }

    /// <summary>往行集合里加一行，并指定它是不是表头行。</summary>
    /// <param name="row">行集合。</param>
    /// <param name="isHeader">是否表头行。</param>
    /// <param name="children">该行的单元格内容。</param>
    public static void Add(this ControlCollection<TableRow> row, bool isHeader, params Control[] children)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.Add(new TableRow(isHeader, children ?? throw new ArgumentNullException(nameof(children))));
    }

    /// <summary>往行集合里加一行，单元格已经建好。</summary>
    /// <param name="row">行集合。</param>
    /// <param name="children">该行的单元格。</param>
    public static void Add(this ControlCollection<TableRow> row, TableCell[] children)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.Add(new TableRow(children ?? throw new ArgumentNullException(nameof(children))));
    }

    /// <summary>给控件加一条样式并返回它自己（便于链式构造）。</summary>
    /// <typeparam name="T">控件类型。</typeparam>
    /// <param name="control">目标控件。</param>
    /// <param name="name">CSS 属性名。</param>
    /// <param name="value">CSS 属性值。</param>
    public static T AddStyle<T>(this T control, string name, string value)
        where T : Control
    {
        ArgumentNullException.ThrowIfNull(control);
        control.Styles[name] = value;
        return control;
    }
}
