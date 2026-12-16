using System.Globalization;
using LinqCode.Arc.Localization;
using LinqCode.Core.Charts;

namespace LinqCode.Arc.Services.Results;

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

    /// <summary>
    /// 产出这一块的脚本行号（1 起）；未知为 <c>null</c>。
    /// 「从编辑器滚动结果」按它找「光标行之前最近的一次输出」。
    /// </summary>
    public int? SourceLine { get; internal set; }
}

/// <summary>纯文本块（<c>Dump("...")</c>、<c>Console.WriteLine</c> 与 HTML 降级后的正文）。</summary>
public sealed class TextResult(string title, string text) : DocumentResult(title)
{
    public string Text { get; } = text;
}

/// <summary>
/// 图片块（脚本 <c>Util.Image(...)</c> 的产物）。
/// </summary>
/// <remarks>
/// 服务层只带原始字节与 MIME：解码成 <c>Bitmap</c> 要用 Avalonia 类型，而这一层不引用界面库；
/// 解码放在 <c>LinqCode.Arc</c> 的绑定转换器里，坏图返回 null 而不是把界面炸掉。
/// </remarks>
public sealed class ImageResult(string title, byte[] data, string mime) : DocumentResult(title)
{
    public byte[] Data { get; } = data;

    /// <summary>来自 data URI 的 MIME（<c>image/png</c> 之类），仅用于提示，不参与解码。</summary>
    public string Mime { get; } = mime;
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
public sealed class GridCell(string? value, double width)
{
    /// <summary>原始值：<c>null</c> 表示这一格没有数据。复制/导出要用它，不能拿显示文本冒充数据。</summary>
    public string? Value { get; } = value;

    /// <summary>空值统一写成 <c>null</c>，与 LINQPad 的显示习惯一致。</summary>
    public string Text { get; } = value ?? "null";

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
        int? totalRows = null,
        bool hasMore = false)
        : base(title)
    {
        Columns = columns;
        Rows = rows;
        TotalRows = totalRows;
        HasMore = hasMore;
    }

    public IReadOnlyList<GridColumn> Columns { get; }

    public IReadOnlyList<GridRow> Rows { get; }

    /// <summary>未截断时的总行数；为空表示就是 <see cref="Rows"/> 这么长。</summary>
    public int? TotalRows { get; }

    /// <summary>
    /// 源结果被上限截断（后面还有没传过来的行）。行数必须写成 <c>10000+</c>：
    /// 写成 <c>10000</c> 等于告诉用户「这就是全部」。
    /// </summary>
    public bool HasMore { get; }

    public string RowCountText
    {
        get
        {
            var hub = ArcLocalizationHub.Current;
            var count = Rows.Count.ToString(CultureInfo.InvariantCulture);
            if (HasMore)
            {
                return hub?.Format("Grid.Rows", count + "+") ?? $"{count}+ 行";
            }

            if (TotalRows is null or 0 || TotalRows == Rows.Count)
            {
                return hub?.Format("Grid.Rows", count) ?? $"{count} 行";
            }

            return hub?.Format("Grid.RowsOfTotal", count, TotalRows.Value.ToString(CultureInfo.InvariantCulture))
                ?? $"{count} / {TotalRows} 行";
        }
    }
}

/// <summary>图表块：只带数据描述，坐标与颜色由界面层的 `<c>ChartView</c>` 从同一份几何算。</summary>/// <remarks>
/// 服务层刻意不预先算像素：窗口一缩放就要重算，算在这里等于把布局和界面尺寸绑死。
/// </remarks>
public sealed class ChartResult(string title, ChartSpec spec) : DocumentResult(title)
{
    public ChartSpec Spec { get; } = spec;

    /// <summary>
    /// 要不要显示块标题。图内已经画了标题时不再重复一行小字；
    /// 只有脚本没给标题（<c>Chart()</c> 没传 title）时才用块标题兜底。
    /// </summary>
    public bool ShowBlockTitle => string.IsNullOrWhiteSpace(Spec.Title);
}

/// <summary>执行异常或宿主返回的错误载荷。</summary>
public sealed class ErrorResult(string title, string message) : DocumentResult(title){
    public string Message { get; } = message;
}

/// <summary>一条编译诊断。行列为 1 起，直接拼成 <c>path(行,列)</c> 的常见形态。</summary>
public sealed class DiagnosticResult(
    string code,
    string message,
    int line,
    int column,
    bool isError) : DocumentResult(isError ? Loc("Results.Error", "错误") : Loc("Results.Warning", "警告"))
{
    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public string Code { get; } = code;

    public string Message { get; } = message;

    public string Location { get; } = $"({line},{column})";

    public bool IsError { get; } = isError;
}
