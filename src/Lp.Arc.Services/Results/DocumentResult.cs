namespace Lp.Arc.Services.Results;

/// <summary>
/// 结果区里的一块内容。按子类分模板：文本、表格、错误、诊断各有各的排版。
/// </summary>
/// <remarks>
/// 用「子类 + 隐式 DataTemplate」而不是「一个视图模型加七种可见性开关」：
/// 后者在 XAML 里会堆出一串互相排斥的 <c>IsVisible</c>，加一种结果就要动所有模板。
/// </remarks>
public abstract class DocumentResult
{
    protected DocumentResult(string title) => Title = title;

    /// <summary>块标题：<c>Console</c>、<c>Dump</c>、<c>错误</c> 之类。</summary>
    public string Title { get; }
}

/// <summary>纯文本块（<c>Dump("...")</c>、<c>Console.WriteLine</c> 与 HTML 降级后的正文）。</summary>
public sealed class TextResult(string title, string text) : DocumentResult(title)
{
    public string Text { get; } = text;
}

/// <summary>一列：表头文字与统一列宽。</summary>
/// <remarks>
/// 列宽算在这里而不是交给表格自动量：表头与单元格分别是两个 ItemsControl，
/// 自动量宽会各算各的，导致表头与数据错位。同一列共用同一条宽度是唯一能保证对齐的办法。
/// </remarks>
public sealed class GridColumn(string header, double width)
{
    public string Header { get; } = header;

    public double Width { get; } = width;
}

/// <summary>一个单元格：文字与所属列的宽度。</summary>
public sealed class GridCell(string? text, double width)
{
    /// <summary>空值统一写成 <c>null</c>，与 LINQPad 的显示习惯一致。</summary>
    public string Text { get; } = text ?? "null";

    public double Width { get; } = width;
}

/// <summary>表格里的一行。单元格已由功能层格式化成字符串，这里只负责显示。</summary>
public sealed class GridRow(IReadOnlyList<GridCell> cells)
{
    public IReadOnlyList<GridCell> Cells { get; } = cells;
}

/// <summary>表格块：列名 + 行。</summary>
public sealed class GridResult : DocumentResult
{
    public GridResult(
        string title,
        IReadOnlyList<GridColumn> columns,
        IReadOnlyList<GridRow> rows,
        int? totalRows = null)
        : base(title)
    {
        Columns = columns;
        Rows = rows;
        TotalRows = totalRows;
    }

    public IReadOnlyList<GridColumn> Columns { get; }

    public IReadOnlyList<GridRow> Rows { get; }

    /// <summary>未截断时的总行数；为空表示就是 <see cref="Rows"/> 这么长。</summary>
    public int? TotalRows { get; }

    public string RowCountText => TotalRows is null or 0 || TotalRows == Rows.Count
        ? $"{Rows.Count} 行"
        : $"{Rows.Count} / {TotalRows} 行";
}

/// <summary>执行异常或宿主返回的错误载荷。</summary>
public sealed class ErrorResult(string title, string message) : DocumentResult(title)
{
    public string Message { get; } = message;
}

/// <summary>一条编译诊断。行列为 1 起，直接拼成 <c>path(行,列)</c> 的常见形态。</summary>
public sealed class DiagnosticResult(
    string code,
    string message,
    int line,
    int column,
    bool isError) : DocumentResult(isError ? "错误" : "警告")
{
    public string Code { get; } = code;

    public string Message { get; } = message;

    public string Location { get; } = $"({line},{column})";

    public bool IsError { get; } = isError;
}
