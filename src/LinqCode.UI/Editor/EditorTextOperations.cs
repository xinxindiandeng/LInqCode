using System.Text;

namespace LinqCode.UI.Editor;

/// <summary>一次文本操作的结果：新全文 + 操作后应保持的选中区间。</summary>
public readonly record struct TextOperationResult(string Text, int SelectionStart, int SelectionLength);

/// <summary>
/// 纯文本的编辑操作（不依赖 AvalonEdit），便于单元测试。
/// </summary>
/// <remarks>
/// 【为什么单独抽出来】行首注释、整行移动这类逻辑要处理 CRLF/LF、末行无换行、空行等边界，
/// 塞进界面事件里既难测也容易在某个分支上把选择区算错。这里只做字符串变换，界面层负责应用。
/// </remarks>
public static class EditorTextOperations
{
    private const string CommentPrefix = "//";

    /// <summary>
    /// 切换选中行的注释：全部已注释则取消，否则统一加 <c>// </c>。
    /// </summary>
    /// <remarks>空行不参与判断也不加注释——给空行加 <c>//</c> 只会制造噪音。</remarks>
    public static TextOperationResult ToggleComment(string text, int selectionStart, int selectionLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (first, last, start, end) = ResolveLineRange(text, selectionStart, selectionLength);
        var lines = EnumerateLines(text, first, last);

        var meaningful = lines.Where(line => !string.IsNullOrWhiteSpace(line.Content)).ToArray();
        if (meaningful.Length == 0)
        {
            return new TextOperationResult(text, start, end - start);
        }

        var remove = meaningful.All(line => HasComment(line.Content, out _));
        var builder = new StringBuilder(text);
        var delta = 0;

        // 从后往前改：靠前的偏移不会因为后面的增删而失效。
        for (var index = lines.Count - 1; index >= 0; index--)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line.Content))
            {
                continue;
            }

            if (remove)
            {
                HasComment(line.Content, out var indent);
                var removeLength = CommentPrefix.Length + (line.Content.Length > indent + 2 && line.Content[indent + 2] == ' ' ? 1 : 0);
                builder.Remove(line.Offset + indent, removeLength);
                delta -= removeLength;
            }
            else
            {
                var indentLength = line.Content.Length - line.Content.TrimStart().Length;
                builder.Insert(line.Offset + indentLength, CommentPrefix + " ");
                delta += CommentPrefix.Length + 1;
            }
        }

        var length = end - start + delta;
        return new TextOperationResult(builder.ToString(), start, Math.Max(0, length));
    }

    /// <summary>
    /// 单向注释：<paramref name="comment"/> 为 true 时只补注释，false 时只去注释。
    /// </summary>
    /// <remarks>“注释选中行”和“取消注释”要能分别执行，不能都走切换逻辑，否则混合选区会互相抵消。</remarks>
    public static TextOperationResult SetComment(string text, int selectionStart, int selectionLength, bool comment)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (first, last, start, end) = ResolveLineRange(text, selectionStart, selectionLength);
        var lines = EnumerateLines(text, first, last);
        var builder = new StringBuilder(text);
        var delta = 0;

        for (var index = lines.Count - 1; index >= 0; index--)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line.Content))
            {
                continue;
            }

            var hasComment = HasComment(line.Content, out var indent);
            if (comment == hasComment)
            {
                continue;
            }

            if (comment)
            {
                builder.Insert(line.Offset + indent, CommentPrefix + " ");
                delta += CommentPrefix.Length + 1;
            }
            else
            {
                var removeLength = CommentPrefix.Length +
                    (line.Content.Length > indent + 2 && line.Content[indent + 2] == ' ' ? 1 : 0);
                builder.Remove(line.Offset + indent, removeLength);
                delta -= removeLength;
            }
        }

        return new TextOperationResult(builder.ToString(), start, Math.Max(0, end - start + delta));
    }

    /// <summary>复制当前选中的整行（无选区时复制光标所在行），光标落在副本行首。</summary>
    public static TextOperationResult DuplicateLines(string text, int selectionStart, int selectionLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (first, last, start, end) = ResolveLineRange(text, selectionStart, selectionLength);
        var lines = EnumerateLines(text, first, last);
        var newline = DetectNewLine(text);

        var block = text[start..end];
        var trailing = lines[^1].DelimiterLength == 0 ? newline : string.Empty;
        var insertion = newline + block + trailing;
        var builder = new StringBuilder(text);
        builder.Insert(end, insertion);

        var caret = end + newline.Length;
        return new TextOperationResult(builder.ToString(), caret, 0);
    }

    /// <summary>把选中的整行上移或下移一行；已经到顶/到底时原样返回。</summary>
    public static TextOperationResult MoveLines(string text, int selectionStart, int selectionLength, int direction)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (first, last, start, end) = ResolveLineRange(text, selectionStart, selectionLength);
        var lines = EnumerateLines(text, first, last);

        if (direction < 0)
        {
            if (first == 0)
            {
                return new TextOperationResult(text, start, end - start);
            }

            var previous = EnumerateLines(text, first - 1, first - 1)[0];
            var newline = previous.DelimiterLength > 0 ? previous.Delimiter : DetectNewLine(text);
            var block = text[start..end];
            // 区域到选中块末尾为止（不含块后的换行），因此替换文本也不能带尾部换行，否则会多出一行。
            var replacement = block + newline + previous.Content;
            return Replace(text, previous.Offset, end, replacement, previous.Offset, block.Length);
        }

        if (last >= CountLines(text) - 1)
        {
            return new TextOperationResult(text, start, end - start);
        }

        var next = EnumerateLines(text, last + 1, last + 1)[0];
        var newlineText = DetectNewLine(text);
        var selected = text[start..end];
        var regionEnd = next.Offset + next.Content.Length + next.DelimiterLength;
        var replacementText = next.Content + newlineText + selected + next.Delimiter;
        var newStart = start + next.Content.Length + newlineText.Length;
        return Replace(text, start, regionEnd, replacementText, newStart, selected.Length);
    }

    /// <summary>
    /// 把选中的整行包进一对花括号（参考实现的 Bracify）：块内整体右移 4 空格，花括号与块首行同缩进。
    /// </summary>
    public static TextOperationResult Bracify(string text, int selectionStart, int selectionLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (first, last, start, end) = ResolveLineRange(text, selectionStart, selectionLength);
        var lines = EnumerateLines(text, first, last);
        var newline = DetectNewLine(text);

        // 花括号对齐到块里最浅的那一层缩进；空行不参与，避免把整块往左带。
        var indent = lines
            .Where(line => !string.IsNullOrWhiteSpace(line.Content))
            .Select(line => line.Content.Length - line.Content.TrimStart().Length)
            .DefaultIfEmpty(0)
            .Min();
        var pad = new string(' ', indent);
        var inner = string.Join(
            newline,
            lines.Select(line => string.IsNullOrWhiteSpace(line.Content) ? string.Empty : "    " + line.Content));

        var replacement = pad + "{" + newline + inner + newline + pad + "}";
        var result = Replace(text, start, end, replacement, start + pad.Length + 1 + newline.Length, inner.Length);
        return result;
    }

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

    private static bool HasComment(string content, out int indent)
    {
        indent = content.Length - content.TrimStart().Length;
        return content.AsSpan(indent).StartsWith(CommentPrefix, StringComparison.Ordinal);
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
