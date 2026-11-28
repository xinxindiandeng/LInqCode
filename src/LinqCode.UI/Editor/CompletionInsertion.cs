namespace LinqCode.UI.Editor;

/// <summary>
/// 补全插入的纯文本规则（不做任何 UI 操作，便于单测）。
/// </summary>
/// <remarks>
/// 【关键取舍】把"补不补括号、多行片段怎么缩进、插入符落在哪"从控件里抽出来。
/// 这些规则最容易出错（多一个括号、缩进全丢、插入符跑到行尾），放在控件里只能靠肉眼验收；
/// 抽成纯函数后可以逐条锁定行为。
/// </remarks>
public static class CompletionInsertion
{
    /// <summary>插入文本与插入符落点。</summary>
    public readonly record struct Result(string Text, int CaretOffset);

    /// <param name="insertText">补全项要插入的文本（可能带 <c>()</c> 或换行）。</param>
    /// <param name="caretOffset">补全项自带的落点（相对插入文本）；-1 表示末尾。</param>
    /// <param name="follower">被替换区间之后的那个字符；文档结尾传 null。</param>
    /// <param name="indent">当前行的缩进，用于多行模板重排。</param>
    public static Result Prepare(string insertText, int caretOffset, char? follower, string indent)
    {
        var text = insertText;

        if (text.EndsWith("()", StringComparison.Ordinal) && follower == '(')
        {
            // 后面已经跟着 `(`：补上括号会变成 `ToUpper()(`。
            text = text[..^2];
            caretOffset = text.Length;
        }

        var caret = caretOffset >= 0 ? Math.Min(caretOffset, text.Length) : text.Length;
        return Reindent(text, indent, caret);
    }

    /// <summary>多行模板：第二行起补当前行缩进；插入符跟随它所在行一起右移。</summary>
    public static Result Reindent(string text, string indent, int caretOffset)
    {
        if (indent.Length == 0 || !text.Contains('\n'))
        {
            return new Result(text, caretOffset);
        }

        var builder = new System.Text.StringBuilder(text.Length + (indent.Length * 4));
        var shifted = caretOffset;
        var lineStart = 0;
        var index = 0;

        while (index <= text.Length)
        {
            if (index == text.Length || text[index] == '\n')
            {
                var line = text[lineStart..index];
                if (lineStart > 0 && line.Length > 0)
                {
                    // 除首行外每行都加缩进；插入符在改写点之后就要跟着右移。
                    if (lineStart <= caretOffset)
                    {
                        shifted += indent.Length;
                    }

                    builder.Append(indent);
                }

                builder.Append(line);
                if (index < text.Length)
                {
                    builder.Append('\n');
                }

                lineStart = index + 1;
            }

            index++;
        }

        return new Result(builder.ToString(), shifted);
    }
}
