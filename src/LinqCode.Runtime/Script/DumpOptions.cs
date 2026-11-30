namespace LINQPad;

/// <summary>Dump 的外观选项（参考实现的 <c>DumpOptions</c>）。</summary>
/// <remarks>
/// 参考实现里这个类还带格式化器接管（<c>SetFormatter</c>）与 UI 表格定制，
/// 那些要改结果管道本身；这里先给最常用的三项：前景色、背景色、额外 CSS 类。
/// </remarks>
/// <example>
/// <code>
/// badRows.Dump("异常行", options: new DumpOptions { BackgroundColor = "#fde7e9" });
/// </code>
/// </example>
public sealed class DumpOptions
{
    /// <summary>文字颜色（CSS 颜色值，如 <c>#c42b1c</c>）。</summary>
    public string? ForegroundColor { get; set; }

    /// <summary>背景颜色（CSS 颜色值）。</summary>
    public string? BackgroundColor { get; set; }

    /// <summary>附加到外层容器的 CSS 类名。</summary>
    public string? CssClass { get; set; }

    /// <summary>把这一块渲染成不展开的折叠块（等价于 <c>collapseTo: 0</c>）。</summary>
    public bool Collapsed { get; set; }

    internal string BuildStyle()
    {
        var style = new System.Text.StringBuilder();
        if (!string.IsNullOrWhiteSpace(ForegroundColor))
        {
            style.Append("color:").Append(ForegroundColor).Append(';');
        }

        if (!string.IsNullOrWhiteSpace(BackgroundColor))
        {
            style.Append("background:").Append(BackgroundColor).Append(";padding:2px 4px;");
        }

        return style.ToString();
    }
}
