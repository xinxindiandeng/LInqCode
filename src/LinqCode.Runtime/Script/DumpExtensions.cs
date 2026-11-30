using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

/// <summary>仅供 <see cref="DumpExtensions.Dump{T}(T, string?, AutoTitleTag)"/> 与标题重载消歧的空标记类型。</summary>
public readonly struct AutoTitleTag;

/// <summary>脚本内可用的 Dump API。写入当前执行会话的结果流。</summary>
public static class DumpExtensions
{
    /// <summary>
    /// 输出对象；未给标题时按「自动生成表头」开关决定是否用调用表达式的源码文本当标题。
    /// </summary>
    /// <remarks>
    /// 末尾的标记参数只用于重载消歧：<c>value.Dump("标题")</c> 的前两个参数与标题重载同型，
    /// 只有多一个带默认值的参数，编译器才会优先选中显式标题重载，而不是把 "标题" 当表达式文本。
    /// </remarks>
    /// <remarks>
    /// 行号由编译器按 <c>#line</c> 映射回查询文件，所以这里拿到的就是编辑器里的行号，
    /// 「从编辑器滚动结果」直接用它定位块。
    /// </remarks>
    public static T Dump<T>(
        this T value,
        [CallerArgumentExpression("value")] string? expression = null,
        AutoTitleTag autoTitle = default,
        [CallerLineNumber] int sourceLine = 0)
    {
        ResultsWriter.Current?.WriteObject(
            value,
            ResultDisplayOptions.GenerateHeadings ? expression : null,
            sourceLine: SourceLine(sourceLine));
        return value;
    }

    public static T Dump<T>(this T value, string? title)
    {
        ResultsWriter.Current?.WriteObject(value, title);
        return value;
    }

    public static T Dump<T>(this T value, int depth)
    {
        ResultsWriter.Current?.WriteObject(value, maxDepth: depth);
        return value;
    }

    public static T Dump<T>(this T value, string? title, int depth)
    {
        ResultsWriter.Current?.WriteObject(value, title, depth);
        return value;
    }

    public static T Dump<T>(this T value, bool toGrid)
    {
        ResultsWriter.Current?.WriteObject(value, toGrid: toGrid);
        return value;
    }

    public static T Dump<T>(this T value, string? title, bool toGrid)
    {
        ResultsWriter.Current?.WriteObject(value, title, toGrid: toGrid);
        return value;
    }

    /// <summary>按调用表达式自动生成标题。</summary>
    public static T DumpTell<T>(
        this T value,
        [CallerArgumentExpression("value")] string? expression = null,
        [CallerLineNumber] int sourceLine = 0)
    {
        ResultsWriter.Current?.WriteObject(value, expression, sourceLine: SourceLine(sourceLine));
        return value;
    }

    public static ReadOnlySpan<char> Dump(
        this ReadOnlySpan<char> value,
        string? title = null,
        [CallerLineNumber] int sourceLine = 0)
    {
        ResultsWriter.Current?.WriteText(value.ToString(), title, SourceLine(sourceLine));
        return value;
    }

    public static ReadOnlySpan<byte> Dump(this ReadOnlySpan<byte> value, string? title = null)
    {
        ResultsWriter.Current?.WriteObject(value.ToArray(), title);
        return value;
    }

    /// <summary>把文本作为独立片段输出，不做对象图展开。</summary>
    public static string DumpText(this string value, string? title = null, [CallerLineNumber] int sourceLine = 0)
    {
        ResultsWriter.Current?.WriteText(value, title, SourceLine(sourceLine));
        return value;
    }

    public static void DumpAll<T>(
        this IEnumerable<T> source,
        string? title = null,
        [CallerLineNumber] int sourceLine = 0) =>
        ResultsWriter.Current?.WriteObject(source, title, sourceLine: SourceLine(sourceLine));

    /// <summary>
    /// 带完整参数的输出（对应参考实现
    /// <c>Dump(description, toDataGrid, withKey, collapseTo, vertical, extraCss, options)</c>）。
    /// </summary>
    /// <param name="description">标题。</param>
    /// <param name="toDataGrid">强制按数据网格渲染；优先于下面的外观参数（网格有自己的渲染路径）。</param>
    /// <param name="withKey">是否连键一起显示；当前仅对字典形态有效，未实现时忽略。</param>
    /// <param name="collapseTo">折叠层级：0 表示折成一个可展开的摘要；大于 0 交给全局嵌套层级处理。</param>
    /// <param name="vertical">纵向排列成员（参考实现里影响表格方向）。</param>
    /// <param name="extraCss">附加 CSS 类名（取其 <c>ToString()</c>）。</param>
    /// <param name="options">外观选项。</param>
    /// <remarks>
    /// 【为什么 <paramref name="description"/> 不给默认值】给成可选会让
    /// <c>Dump()</c> 同时匹配本重载与「自动标题」重载，编译期直接 CS0121 二义。
    /// 参考实现没有这个冲突是因为它只有一套 Dump 签名；我们保留了自动标题那条路，
    /// 于是要求用这组参数的人显式写标题 —— 少一个可选参数，换掉每次调用都可能撞上的二义。
    /// </remarks>
    public static T Dump<T>(
        this T value,
        string? description,
        bool? toDataGrid,
        bool? withKey,
        int? collapseTo,
        bool? vertical,
        object? extraCss,
        DumpOptions? options,
        [CallerLineNumber] int sourceLine = 0)
    {
        _ = withKey;
        if (ResultsWriter.Current is not { } writer)
        {
            return value;
        }

        var line = SourceLine(sourceLine);
        var collapsed = collapseTo is <= 0 || options?.Collapsed == true;
        var style = options?.BuildStyle() ?? string.Empty;
        var css = BuildCssClass(extraCss, options);

        // 网格优先：它有自己的渲染路径（列宽、行物化），套一层 div 只会让它退回普通表格。
        if (toDataGrid == true || (!collapsed && style.Length == 0 && css.Length == 0 && vertical != true))
        {
            writer.WriteObject(value, description, toGrid: toDataGrid, sourceLine: line);
            return value;
        }

        var html = new StringBuilder();
        var className = css.Length == 0 ? "lp-dump" : "lp-dump " + css;
        if (vertical == true)
        {
            className += " lp-vertical";
        }

        html.Append("<div class=\"").Append(className).Append('"');
        if (style.Length > 0)
        {
            html.Append(" style=\"").Append(System.Net.WebUtility.HtmlEncode(style)).Append('"');
        }

        html.Append('>');
        if (collapsed)
        {
            html.Append("<details class=\"lp-collapsible\"><summary>")
                .Append(System.Net.WebUtility.HtmlEncode(description ?? "…"))
                .Append("</summary>");
        }

        html.Append(writer.FormatValue(value));
        if (collapsed)
        {
            html.Append("</details>");
        }

        html.Append("</div>");
        // 折叠时标题已经进了 <summary>，这里再传一次会让同一句话出现两遍。
        writer.WriteHtml(html.ToString(), collapsed ? null : description, line);
        return value;
    }

    private static string BuildCssClass(object? extraCss, DumpOptions? options)
    {
        var parts = new List<string>(2);
        if (extraCss is string { Length: > 0 } css)
        {
            parts.Add(css);
        }

        if (options?.CssClass is { Length: > 0 } optionCss)
        {
            parts.Add(optionCss);
        }

        return string.Join(' ', parts);
    }

    /// <summary>编译器给不出行号时按 0 返回，这里统一换成「未知」。</summary>
    private static int? SourceLine(int line) => line > 0 ? line : null;
}
