using System.Text;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

public static partial class Util
{
    // 值 → 自包含 HTML 字符串：给「要把结果塞进邮件/网页/富文本」的脚本用。
    /// <summary>把一组值渲染成一段自包含 HTML（含样式表，可直接存成 .html 打开）。</summary>
    public static string ToHtmlString(params object?[] objectsToDump) =>
        Render(objectsToDump, enableExpansions: false, maxDepth: FormatOptions.Default.MaxDepth, noHeader: false);

    /// <summary>把一组值渲染成一段自包含 HTML。</summary>
    /// <param name="enableExpansions">
    /// 参考实现用它开启「点击展开深层对象」。这里接受但不改变输出：导出的 HTML 是静态字符串，
    /// 没有脚本通道，折叠状态无法交互（结果区里的折叠是宿主自己画的，不在这条路上）。
    /// </param>
    /// <param name="objectsToDump">要渲染的值。</param>
    public static string ToHtmlString(bool enableExpansions, params object?[] objectsToDump) =>
        Render(objectsToDump, enableExpansions, FormatOptions.Default.MaxDepth, noHeader: false);

    /// <summary>把一组值渲染成 HTML，限制对象图的展开深度。</summary>
    public static string ToHtmlString(int maxDepth, params object?[] objectsToDump) =>
        Render(objectsToDump, enableExpansions: false, maxDepth, noHeader: false);

    /// <summary>把一组值渲染成 HTML；<paramref name="noHeader"/> 为真时只返回片段。</summary>
    public static string ToHtmlString(bool enableExpansions, bool noHeader, params object?[] objectsToDump) =>
        Render(objectsToDump, enableExpansions, FormatOptions.Default.MaxDepth, noHeader);

    /// <summary>把一组值渲染成 HTML，限制展开深度。</summary>
    public static string ToHtmlString(bool enableExpansions, int maxDepth, params object?[] objectsToDump) =>
        Render(objectsToDump, enableExpansions, maxDepth, noHeader: false);

    /// <summary>把一组值渲染成 HTML（全参数形态）。</summary>
    public static string ToHtmlString(
        bool enableExpansions,
        int maxDepth,
        bool noHeader,
        params object?[] objectsToDump) =>
        Render(objectsToDump, enableExpansions, maxDepth, noHeader);

    /// <summary>渲染主体：每个值走与 <c>.Dump()</c> 相同的对象图构建与格式化器。</summary>
    /// <remarks>
    /// 【为什么不另写一套 HTML 生成】结果区、导出文件、这里的字符串三者必须长得一样，
    /// 否则「结果区看着对、导出的是另一份东西」这类问题只能靠肉眼比对发现。
    /// 复用 <see cref="ObjectNodeBuilder"/> + <see cref="HtmlResultsFormatter"/> 一条路走到底。
    /// </remarks>
    private static string Render(object?[] objectsToDump, bool enableExpansions, int maxDepth, bool noHeader)
    {
        ArgumentNullException.ThrowIfNull(objectsToDump);

        var options = FormatOptions.Default with { MaxDepth = Math.Max(maxDepth, 0) };
        var builder = new ObjectNodeBuilder();
        var formatter = new HtmlResultsFormatter();
        var limits = new BuildOptions
        {
            MaxDepth = options.MaxDepth,
            MaxElements = options.MaxElements,
            MaxStringLength = options.MaxStringLength,
        };

        var body = new StringBuilder();
        if (noHeader)
        {
            foreach (var value in objectsToDump)
            {
                body.Append(formatter.Format(builder.Build(value, limits), options));
            }

            return body.ToString();
        }

        var html = new StringBuilder(512);
        html.Append("<!DOCTYPE html>\r\n<html>\r\n<head>\r\n<meta charset=\"utf-8\">\r\n")
            .Append("<title>LINQCode</title>\r\n<style>\r\n")
            .Append(HtmlResultsFormatter.Style(options))
            .Append("\r\n</style>\r\n</head>\r\n<body class=\"linqcode-results\">\r\n");

        foreach (var value in objectsToDump)
        {
            html.Append(formatter.Format(builder.Build(value, limits), options));
        }

        html.Append("\r\n</body>\r\n</html>\r\n");
        return html.ToString();
    }
}
