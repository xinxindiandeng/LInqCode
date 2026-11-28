using System.Text;
using System.Text.RegularExpressions;

namespace LinqCode.Core.Text;

/// <summary>查找选项：区分大小写 / 全字匹配 / 正则。三者与 LINQPad 查找条上的勾选项一一对应。</summary>
public readonly record struct TextSearchOptions(
    bool MatchCase = false,
    bool WholeWord = false,
    bool UseRegex = false);

/// <summary>一处匹配：文档偏移与长度。用偏移而不是行列，是为了让两个前端共用同一份结果。</summary>
public readonly record struct TextMatch(int Offset, int Length)
{
    /// <summary>匹配结束位置（不含）。</summary>
    public int End => Offset + Length;
}

/// <summary>整篇替换的结果：新文本 + 替换处数。</summary>
public readonly record struct TextReplaceResult(string Text, int Count);

/// <summary>
/// 纯文本查找/替换引擎。放在内核而不是界面层，是因为 WPF 与 Avalonia 两套编辑器必须给出
/// <b>完全一致</b>的命中位置与替换结果——各写一份迟早会在全字匹配、正则、绕回这三处上分叉。
/// </summary>
/// <remarks>
/// 只处理字符串，不认识编辑器、文档、光标：调用方负责把结果换算成选区与滚动。
/// 正则带 1 秒超时，防止用户输入 <c>(a+)+$</c> 这类模式把界面线程拖死。
/// </remarks>
public static class TextSearch
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    /// <summary>找出全部匹配。正则模式下长度为零的匹配被跳过，否则循环会原地打转。</summary>
    public static IReadOnlyList<TextMatch> FindAll(
        string? text,
        string? query,
        TextSearchOptions options = default)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
        {
            return [];
        }

        return options.UseRegex
            ? FindAllRegex(text, query, options)
            : FindAllLiteral(text, query, options);
    }

    /// <summary>
    /// 从 <paramref name="startOffset"/> 起找下一处（向前）或上一处（向后）。
    /// 找不到且 <paramref name="wrap"/> 为真时绕回文档另一端，与 F3 的习惯一致。
    /// </summary>
    public static TextMatch? FindNext(
        string? text,
        int startOffset,
        string? query,
        TextSearchOptions options = default,
        bool forward = true,
        bool wrap = true)
    {
        var matches = FindAll(text, query, options);
        if (matches.Count == 0)
        {
            return null;
        }

        var start = Math.Clamp(startOffset, 0, text!.Length);
        if (forward)
        {
            foreach (var match in matches)
            {
                if (match.Offset >= start)
                {
                    return match;
                }
            }

            return wrap ? matches[0] : null;
        }

        for (var i = matches.Count - 1; i >= 0; i--)
        {
            // 向后查找必须严格早于起点，否则当前这一处会被反复选中。
            if (matches[i].Offset < start)
            {
                return matches[i];
            }
        }

        return wrap ? matches[^1] : null;
    }

    /// <summary>替换全部匹配，返回新文本与替换处数。替换串按字面量插入，不解释 <c>$1</c>。</summary>
    public static TextReplaceResult ReplaceAll(
        string? text,
        string? query,
        string? replacement,
        TextSearchOptions options = default)
    {
        var source = text ?? string.Empty;
        var matches = FindAll(source, query, options);
        if (matches.Count == 0)
        {
            return new TextReplaceResult(source, 0);
        }

        var insert = replacement ?? string.Empty;
        var builder = new StringBuilder(source.Length + matches.Count * Math.Max(0, insert.Length - 1));
        var cursor = 0;
        foreach (var match in matches)
        {
            builder.Append(source, cursor, match.Offset - cursor);
            builder.Append(insert);
            cursor = match.End;
        }

        builder.Append(source, cursor, source.Length - cursor);
        return new TextReplaceResult(builder.ToString(), matches.Count);
    }

    /// <summary>替换单处。偏移越界或长度不符时原样返回，调用方据此判断"这一处已经失效"。</summary>
    public static string ReplaceOne(string? text, TextMatch match, string? replacement)
    {
        var source = text ?? string.Empty;
        if (match.Offset < 0 || match.Length <= 0 || match.End > source.Length)
        {
            return source;
        }

        return string.Concat(
            source.AsSpan(0, match.Offset),
            replacement ?? string.Empty,
            source.AsSpan(match.End));
    }

    private static List<TextMatch> FindAllLiteral(string text, string query, TextSearchOptions options)
    {
        var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var matches = new List<TextMatch>();
        var index = 0;
        while (index <= text.Length - query.Length)
        {
            var found = text.IndexOf(query, index, comparison);
            if (found < 0)
            {
                break;
            }

            if (!options.WholeWord || IsWholeWord(text, found, query.Length))
            {
                matches.Add(new TextMatch(found, query.Length));
            }

            // 非重叠推进：与编辑器的"下一处"语义一致，也避免替换时同一段被插两次。
            index = found + Math.Max(1, query.Length);
        }

        return matches;
    }

    private static List<TextMatch> FindAllRegex(string text, string query, TextSearchOptions options)
    {
        Regex regex;
        try
        {
            regex = new Regex(
                query,
                options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase,
                RegexTimeout);
        }
        catch (ArgumentException)
        {
            // 用户可能正在敲 "(" ：不抛，只当作"暂无匹配"，输入补齐后自然会命中。
            return [];
        }

        var matches = new List<TextMatch>();
        try
        {
            foreach (Match match in regex.Matches(text))
            {
                if (match.Length > 0)
                {
                    matches.Add(new TextMatch(match.Index, match.Length));
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // 超时同样降级为"没有匹配"，不让界面线程卡在回溯上。
            return [];
        }

        return matches;
    }

    /// <summary>
    /// 全字匹配：匹配两端紧邻的字符都不能是标识符字符。
    /// 汉字算"字"，因此中文里整段命中才叫命中——与 <c>\b</c> 在 CJK 上的表现不同，这里取更符合直觉的一种。
    /// </summary>
    private static bool IsWholeWord(string text, int offset, int length)
    {
        var before = offset - 1;
        var after = offset + length;
        var leftOk = before < 0 || !IsWordChar(text[before]);
        var rightOk = after >= text.Length || !IsWordChar(text[after]);
        return leftOk && rightOk;
    }

    private static bool IsWordChar(char value) => char.IsLetterOrDigit(value) || value == '_';
}
