using System.Text;

namespace LinqCode.UI.Editor;

// 行边界与换行的公共原语：行号换算、逐行枚举、换行样式探测、区间替换。
public static partial class EditorTextOperations
{
    private static TextOperationResult Replace(
        string text,
        int start,
        int end,
        string replacement,
        int selectionStart,
        int selectionLength)
    {
        var builder = new StringBuilder(text);
        builder.Remove(start, end - start);
        builder.Insert(start, replacement);
        return new TextOperationResult(builder.ToString(), selectionStart, selectionLength);
    }

    /// <summary>把偏移换算成首/末行号，并返回整行边界（用于把部分选择扩成整行）。</summary>
    private static (int First, int Last, int Start, int End) ResolveLineRange(
        string text,
        int selectionStart,
        int selectionLength)
    {
        selectionStart = Math.Clamp(selectionStart, 0, text.Length);
        var selectionEnd = Math.Clamp(selectionStart + selectionLength, selectionStart, text.Length);

        var start = text.LastIndexOf('\n', Math.Max(0, selectionStart - 1)) + 1;
        var end = selectionEnd;
        while (end < text.Length && text[end] != '\r' && text[end] != '\n')
        {
            end++;
        }

        var first = CountNewLines(text, start);
        var last = CountNewLines(text, Math.Max(start, selectionEnd - 1));
        return (first, last, start, end);
    }

    private static int CountLines(string text)
    {
        var count = 0;
        foreach (var _ in text)
        {
            if (_ == '\n')
            {
                count++;
            }
        }

        return count + 1;
    }

    private static int CountNewLines(string text, int offset)
    {
        var count = 0;
        for (var index = 0; index < Math.Min(offset, text.Length); index++)
        {
            if (text[index] == '\n')
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>按行号区间枚举行；行内容不含换行符，但保留换行符长度用于原样拼接。</summary>
    private static List<LineInfo> EnumerateLines(string text, int first, int last)
    {
        var lines = new List<LineInfo>();
        var offset = 0;
        var lineNumber = 0;

        while (offset <= text.Length)
        {
            var end = offset;
            while (end < text.Length && text[end] != '\r' && text[end] != '\n')
            {
                end++;
            }

            var delimiterLength = end < text.Length
                ? (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1)
                : 0;

            if (lineNumber >= first && lineNumber <= last)
            {
                lines.Add(new LineInfo(
                    offset,
                    text[offset..end],
                    delimiterLength == 0 ? string.Empty : text.Substring(end, delimiterLength),
                    delimiterLength));
            }

            if (delimiterLength == 0 || end + delimiterLength > text.Length)
            {
                break;
            }

            offset = end + delimiterLength;
            lineNumber++;
        }

        return lines;
    }

    /// <summary>取文档里第一个出现的换行样式，保持移动/复制后的行尾一致。</summary>
    private static string DetectNewLine(string text)
    {
        var index = text.IndexOf('\n');
        if (index >= 0)
        {
            return index > 0 && text[index - 1] == '\r' ? "\r\n" : "\n";
        }

        return text.Contains('\r') ? "\r" : Environment.NewLine;
    }

    private readonly record struct LineInfo(int Offset, string Content, string Delimiter, int DelimiterLength);
}
