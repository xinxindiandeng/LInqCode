using System.Text;

namespace LinqCode.UI.Editor;

// 整行编辑动作：复制、上下移动、花括号包裹（Bracify）。
public static partial class EditorTextOperations
{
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
}
