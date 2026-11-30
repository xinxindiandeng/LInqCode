using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using LinqCode.Core.Charts;
using LinqCode.Core.Results;
using LinqCode.Runtime.Results;

namespace LINQPad;

public static partial class Util
{
    // 原始 HTML 与横向/纵向排布：三者共用 WriteRun 的容器协议。
    /// <summary>把一段 HTML 原样写进结果区（参考实现的 <c>Util.RawHtml</c>）。</summary>
    /// <remarks>
    /// 信任边界与查询代码相同：标记由脚本作者提供，不转义、不净化。
    /// 返回 <c>void</c>：表达式模式会自动 Dump 返回值，若返回字符串会再印一遍转义后的原文。
    /// </remarks>
    public static void RawHtml(string html, string? title = null, [CallerLineNumber] int sourceLine = 0) =>
        ResultsWriter.Current?.WriteHtml(html, title, sourceLine > 0 ? sourceLine : null);

    /// <summary>把若干值横向排成一行输出（参考实现的 <c>Util.HorizontalRun</c>）。</summary>
    /// <param name="withGaps">是否在元素之间留间距；参考实现里竖排无间距，横排可带标题。</param>
    /// <remarks>
    /// 返回 <c>void</c>，理由同 <see cref="RawHtml"/>：表达式模式会把返回值再 Dump 一遍。
    /// <para>
    /// 元素没有行号：「params 必须放最后」与 <c>[CallerLineNumber]</c> 冲突，
    /// 「从编辑器滚动结果」对这类输出只能靠前一个已知行号块定位。
    /// </para>
    /// </remarks>
    public static void HorizontalRun(bool withGaps, params object?[] elements) =>
        WriteRun("lp-hrun", withGaps ? 16 : 0, elements);

    /// <summary>横向排列，元素之间不留间距。</summary>
    public static void HorizontalRun(params object?[] elements) => WriteRun("lp-hrun", 0, elements);

    /// <summary>把若干值纵向排列输出（参考实现的 <c>Util.VerticalRun</c>）。</summary>
    public static void VerticalRun(params object?[] elements) => WriteRun("lp-vrun", 0, elements);

    private static void WriteRun(string cssClass, int gap, object?[] elements)
    {
        if (elements.Length == 0 || ResultsWriter.Current is not { } writer)
        {
            return;
        }

        var html = new StringBuilder("<div class=\"").Append(cssClass).Append('"');
        if (cssClass == "lp-hrun")
        {
            // 布局写在内联样式里：导出 HTML 时没有结果区的样式表，靠类名排版会塌成一列。
            html.Append(" style=\"display:flex;align-items:flex-start;flex-wrap:wrap");
            if (gap > 0)
            {
                html.Append(";gap:").Append(gap).Append("px");
            }

            html.Append('"');
        }

        html.Append('>');
        foreach (var element in elements)
        {
            html.Append("<div class=\"lp-run-item\">")
                .Append(writer.FormatValue(element))
                .Append("</div>");
        }

        html.Append("</div>");
        writer.WriteHtml(html.ToString());
    }
}
