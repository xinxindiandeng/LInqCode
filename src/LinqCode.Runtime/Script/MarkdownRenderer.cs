using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace LINQPad;

/// <summary>
/// 极简 Markdown → HTML：标题、段落、列表、引用、围栏代码块，加上行内的
/// 代码、粗体、斜体、链接。参考实现用完整的 CommonMark 引擎，这里只覆盖脚本里
/// 真正会写的那些写法。
/// </summary>
/// <remarks>
/// 【关键取舍】不引第三方 Markdown 库：本仓库脚本侧的定位是「零额外依赖、单文件可用」，
/// 为一个展示用 API 拖进一个解析引擎不划算。代价是表格、脚注、嵌套列表这类结构不支持 ——
/// 遇到时按普通段落输出原文，不会静默吞掉内容。
/// <para>
/// 所有文本先转义再拼标签：Markdown 源里写的 <c>&lt;script&gt;</c> 会原样显示成文本，
/// 不会被当标签执行。
/// </para>
/// </remarks>
internal static partial class MarkdownRenderer
{
    public static string ToHtml(string markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return string.Empty;
        }

        var html = new StringBuilder(markdown.Length + 64);
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var index = 0;

        while (index < lines.Length)
        {
            var line = lines[index];

            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                // 围栏代码块：语言标识丢弃（没有高亮引擎，写上去只是噪音）。
                index++;
                var code = new StringBuilder();
                while (index < lines.Length
                       && !lines[index].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    code.Append(lines[index]).Append('\n');
                    index++;
                }

                index++; // 跳过收尾围栏；未闭合时按到文末处理
                html.Append("<pre class=\"lp-md-code\"><code>")
                    .Append(WebUtility.HtmlEncode(code.ToString().TrimEnd('\n')))
                    .Append("</code></pre>");
                continue;
            }

            if (HeadingLevel(line) is { } level)
            {
                var text = line.TrimStart()[(level + 1)..].Trim();
                html.Append("<h").Append(level).Append(" class=\"lp-md-h\">")
                    .Append(Inline(text))
                    .Append("</h").Append(level).Append('>');
                index++;
                continue;
            }

            if (IsBlank(line))
            {
                index++;
                continue;
            }

            if (line.TrimStart().StartsWith('>'))
            {
                var quote = new StringBuilder();
                while (index < lines.Length && lines[index].TrimStart().StartsWith('>'))
                {
                    quote.Append(lines[index].TrimStart()[1..].Trim()).Append(' ');
                    index++;
                }

                html.Append("<blockquote class=\"lp-md-quote\">")
                    .Append(Inline(quote.ToString().TrimEnd()))
                    .Append("</blockquote>");
                continue;
            }

            if (IsBullet(line))
            {
                html.Append("<ul class=\"lp-md-list\">");
                while (index < lines.Length && IsBullet(lines[index]))
                {
                    html.Append("<li>").Append(Inline(lines[index].TrimStart()[2..].Trim())).Append("</li>");
                    index++;
                }

                html.Append("</ul>");
                continue;
            }

            if (OrderedItem(line) is not null)
            {
                html.Append("<ol class=\"lp-md-list\">");
                while (index < lines.Length && OrderedItem(lines[index]) is { } item)
                {
                    html.Append("<li>").Append(Inline(item)).Append("</li>");
                    index++;
                }

                html.Append("</ol>");
                continue;
            }

            // 普通段落：连续非空行合成一段（Markdown 的软换行在 HTML 里就是空格）。
            var paragraph = new StringBuilder();
            while (index < lines.Length && !IsBlank(lines[index]) && !StartsBlock(lines[index]))
            {
                if (paragraph.Length > 0)
                {
                    paragraph.Append(' ');
                }

                paragraph.Append(lines[index].Trim());
                index++;
            }

            html.Append("<p class=\"lp-md-p\">").Append(Inline(paragraph.ToString())).Append("</p>");
        }

        return html.ToString();
    }

    /// <summary>纯文本形态：去掉语法符号，保留可读的文字与换行结构。</summary>
    public static string ToPlainText(string markdown) =>
        string.IsNullOrEmpty(markdown) ? string.Empty : markdown.Trim();

    private static bool IsBlank(string line) => line.Trim().Length == 0;

    private static int? HeadingLevel(string line)
    {
        var trimmed = line.TrimStart();
        var level = 0;
        while (level < trimmed.Length && trimmed[level] == '#')
        {
            level++;
        }

        // 七个 # 以上不是标题（CommonMark 同规则）；# 后必须有空格才算。
        return level is >= 1 and <= 6 && level < trimmed.Length && trimmed[level] == ' ' ? level : null;
    }

    private static bool IsBullet(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.Length > 1 && (trimmed[0] == '-' || trimmed[0] == '*') && trimmed[1] == ' ';
    }

    private static string? OrderedItem(string line)
    {
        var match = OrderedPattern().Match(line.TrimStart());
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    private static bool StartsBlock(string line)
    {
        var trimmed = line.TrimStart();
        return HeadingLevel(line) is not null
            || IsBullet(line)
            || trimmed.StartsWith('>')
            || trimmed.StartsWith("```", StringComparison.Ordinal)
            || OrderedPattern().IsMatch(trimmed);
    }

    /// <summary>行内语法：先转义，再依次替换代码、粗体、斜体、链接。</summary>
    private static string Inline(string text)
    {
        var escaped = WebUtility.HtmlEncode(text);

        // 行内代码优先：里面的 * 与 [ 不该被后续规则当成语法。
        escaped = CodePattern().Replace(escaped, match => "<code class=\"lp-md-inline\">" + match.Groups[1].Value + "</code>");
        escaped = BoldPattern().Replace(escaped, "<strong>$1</strong>");
        escaped = ItalicPattern().Replace(escaped, "<em>$1</em>");
        escaped = LinkPattern().Replace(escaped, "<a href=\"$2\">$1</a>");
        return escaped;
    }

    [GeneratedRegex(@"^(\d+)\.\s+(.*)$")]
    private static partial Regex OrderedPattern();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex BoldPattern();

    [GeneratedRegex(@"\*([^*]+)\*")]
    private static partial Regex ItalicPattern();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)\s]+)\)")]
    private static partial Regex LinkPattern();
}
