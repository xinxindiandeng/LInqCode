using System.Text;
using LinqCode.Core.Queries;

namespace LinqCode.Core.Text;

/// <summary>
/// 「复制为 Markdown / StackOverflow 代码块」的文本生成。
/// 界面只负责取选中内容与写剪贴板，围栏规则放在内核，两端复制出来的一字不差。
/// </summary>
public static class CodeClipboardText
{
    /// <summary>把一段代码包成围栏代码块；内容为空白时返回空串（调用方据此提示「先选中」）。</summary>
    /// <param name="code">选中的代码正文。</param>
    /// <param name="language">围栏语言标签，如 <c>csharp</c> / <c>sql</c>；空表示不带标签。</param>
    public static string MarkdownCodeBlock(string? code, string? language)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        // 围栏必须比正文里最长的一串反引号更长，否则正文自带的 ``` 会把代码块提前闭合，
        // 粘到 StackOverflow 上后半段就跑出代码块了。
        var fenceLength = 3;
        var run = 0;
        foreach (var ch in code)
        {
            if (ch != '`')
            {
                run = 0;
                continue;
            }

            run++;
            if (run >= fenceLength)
            {
                fenceLength = run + 1;
            }
        }

        var fence = new string('`', fenceLength);
        var tag = string.IsNullOrWhiteSpace(language) ? string.Empty : language.Trim().ToLowerInvariant();
        var body = code.Replace("\r\n", "\n").TrimEnd('\n');
        return $"{fence}{tag}\n{body}\n{fence}";
    }

    /// <summary>查询种类 → Markdown 围栏语言标签：SQL 用 sql，其余 C# 形态统一 csharp。</summary>
    public static string LanguageTag(QueryKind kind) => kind == QueryKind.Sql ? "sql" : "csharp";

    /// <summary>
    /// 把一段文本转成 C# 字符串字面量（含前后双引号），供「粘贴为转义字符串」用。
    /// 空串返回 <c>""</c>；<c>\r\n</c> 与单独的 <c>\r</c> 都收敛成一个 <c>\n</c>；
    /// 其余控制字符写成 <c>\uXXXX</c>，非 ASCII 原样保留（C# 源码本就支持 Unicode 字面量）。
    /// </summary>
    /// <param name="text">剪贴板里的原始文本。</param>
    public static string StringLiteral(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "\"\"";
        }

        var builder = new StringBuilder(text.Length + 2);
        builder.Append('"');
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            switch (ch)
            {
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\r':
                    // \r\n 与单独的 \r 都只出一个 \n：粘进来的 Windows 换行不该变成两个。
                    if (i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    builder.Append("\\n");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\0':
                    builder.Append("\\0");
                    break;
                default:
                    if (char.IsControl(ch))
                    {
                        builder.Append("\\u").Append(((int)ch).ToString("x4"));
                    }
                    else
                    {
                        builder.Append(ch);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }
}
