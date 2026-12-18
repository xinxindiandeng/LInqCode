using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LinqCode.Core.Text;

/// <summary>
/// 把结果区的 HTML 压成可读纯文本。
/// </summary>
/// <remarks>
/// <para>
/// 【为什么用正则而不是 XML/DOM】这份 HTML 是本仓库自己产的，但里面有 <c>&lt;br&gt;</c>、
/// 命名实体与内联 SVG —— 严格解析器碰到一处不合法就整段抛异常，而这里的目标是
/// 「尽力给点东西看」。正则只做「哪些标签算换行、哪些整段丢掉」，出错也只是排版糙一点。
/// </para>
/// <para>
/// 【谁在用】终端输出（<c>lprun</c> 的 text 模式）、剪贴板纯文本兜底、WebView 不可用时的降级。
/// 三处口径必须一致：同一段 <c>Util.HorizontalRun</c> 在终端和降级面板里不能长成两种样子。
/// </para>
/// <para>
/// 【信任边界】只读，不执行任何脚本；<c>script</c>/<c>style</c> 的内容按整段丢弃。
/// </para>
/// </remarks>
public static partial class HtmlToText
{
    /// <summary>转换入口；空输入返回空串，绝不抛。</summary>
    public static string Convert(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return string.Empty;
        }

        // 1. 整段丢弃不可见内容（含标签内部的一切）。这一步必须在去标签之前：
        //    否则脚本里的 "<" 会被当成标签起点，把后面的正文一并吃掉。
        var text = ScriptStyleRegex().Replace(html, string.Empty);
        text = CommentRegex().Replace(text, string.Empty);

        // 2. 图片没有像素可看，只保留 alt 文本：整段删掉会让含图结果在终端/降级面板里凭空消失。
        text = ImageTagRegex().Replace(text, match =>
        {
            var alt = AltRegex().Match(match.Value);
            if (!alt.Success)
            {
                return string.Empty;
            }

            return alt.Groups[1].Success ? alt.Groups[1].Value : alt.Groups[2].Value;
        });

        // 3. 单元格之间用制表符分隔，让表格在终端里至少保持「一行一记录」。
        text = CellEndRegex().Replace(text, "\t");

        // 4. 换行点：显式 br 与块级元素的结束标签。
        text = LineBreakRegex().Replace(text, "\n");

        // 5. 其余标签直接删掉，不补空格：浏览器里行内标签本就不占字符，
        //    <strong>粗体</strong>文本 必须是「粗体文本」而不是「粗体 文本」；
        //    词与词之间的空白由源码里的空格保留，块级换行由第 4 步负责。
        text = TagRegex().Replace(text, string.Empty);

        // 6. 实体解码放在去标签之后：<script> 里若含 "&lt;" 已经被丢掉，不会二次解码。
        text = WebUtility.HtmlDecode(text);

        return Normalize(text);
    }

    /// <summary>逐行收边：行内空白压成一个空格，行首尾去掉，空行整行丢弃。</summary>
    /// <remarks>
    /// <c>&amp;nbsp;</c> 解码后是 U+00A0，普通 <c>Trim</c> 不动它 —— 不换掉的话
    /// 表格行会显示成「Ada」与「 Ada」两种对齐，看起来像随机漂移。
    /// <para>
    /// 空行必须丢掉而不是「保留一个」：结果 HTML 的嵌套 div 会在同一处产生连续两个换行，
    /// 保留空行的话 <c>Util.HorizontalRun</c> 的每个元素之间都会多出一个空行。
    /// </para>
    /// </remarks>
    private static string Normalize(string text)
    {
        text = text.Replace('\u00A0', ' ');
        var builder = new StringBuilder(text.Length);
        foreach (var raw in text.Split('\n'))
        {
            var line = SpacesRegex().Replace(raw, " ").Trim();
            if (line.Length == 0)
            {
                continue;
            }

            builder.Append(line).Append('\n');
        }

        return builder.ToString().TrimEnd('\n');
    }

    [GeneratedRegex(@"<(script|style)[^>]*>.*?</\1\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptStyleRegex();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex CommentRegex();

    [GeneratedRegex(@"<img\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex ImageTagRegex();

    [GeneratedRegex(@"\balt\s*=\s*(?:""([^""]*)""|'([^']*)')", RegexOptions.IgnoreCase)]
    private static partial Regex AltRegex();

    [GeneratedRegex(@"</(td|th)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex CellEndRegex();

    [GeneratedRegex(@"<br\s*/?>|</(div|p|tr|li|h[1-6]|table|thead|tbody|pre|blockquote|details|summary|ul|ol|section|article)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreakRegex();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"[ \t\f\v]+")]
    private static partial Regex SpacesRegex();
}
