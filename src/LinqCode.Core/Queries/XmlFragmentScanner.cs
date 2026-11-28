namespace LinqCode.Core.Queries;

/// <summary>定位文本开头的 XML 片段边界；.linq 头部不是完整 XML 文档。</summary>
internal static class XmlFragmentScanner
{
    public static int FindHeaderStart(string text)
    {
        var index = 0;
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            index = 1;
        }

        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        // 跳过可选的 XML 声明（格式规范虽然不建议写，但读取时容错）。
        if (index + 1 < text.Length && text[index] == '<' && text[index + 1] == '?')
        {
            var end = text.IndexOf("?>", index, StringComparison.Ordinal);
            if (end < 0)
            {
                return -1;
            }

            index = end + 2;
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }
        }

        if (index + 1 >= text.Length || text[index] != '<' || !IsNameStart(text[index + 1]))
        {
            return -1;
        }

        return index;
    }

    public static int FindHeaderEnd(string text, int start)
    {
        var depth = 0;
        var index = start;
        while (index < text.Length)
        {
            var lt = text.IndexOf('<', index);
            if (lt < 0)
            {
                break;
            }

            if (StartsWith(text, lt, "<!--"))
            {
                var end = text.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                if (end < 0)
                {
                    return -1;
                }

                index = end + 3;
                continue;
            }

            if (StartsWith(text, lt, "<![CDATA["))
            {
                var end = text.IndexOf("]]>", lt + 9, StringComparison.Ordinal);
                if (end < 0)
                {
                    return -1;
                }

                index = end + 3;
                continue;
            }

            if (StartsWith(text, lt, "<?"))
            {
                var end = text.IndexOf("?>", lt + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    return -1;
                }

                index = end + 2;
                continue;
            }

            var tagEnd = FindTagEnd(text, lt + 1);
            if (tagEnd < 0)
            {
                return -1;
            }

            var isClosing = text[lt + 1] == '/';
            var isSelfClosing = text[tagEnd - 1] == '/';
            if (isClosing)
            {
                depth--;
            }
            else if (!isSelfClosing)
            {
                depth++;
            }

            index = tagEnd + 1;
            if (depth == 0)
            {
                return index;
            }
        }

        return -1;
    }

    public static int LineOf(string text, int position)
    {
        var line = 1;
        for (var i = 0; i < position && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private static int FindTagEnd(string text, int start)
    {
        char quote = '\0';
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            if (quote != '\0')
            {
                if (ch == quote)
                {
                    quote = '\0';
                }

                continue;
            }

            if (ch is '"' or '\'')
            {
                quote = ch;
            }
            else if (ch == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static bool StartsWith(string text, int index, string value) =>
        index + value.Length <= text.Length && text.AsSpan(index, value.Length).SequenceEqual(value);

    private static bool IsNameStart(char ch) => char.IsLetter(ch) || ch is '_' or ':';
}
