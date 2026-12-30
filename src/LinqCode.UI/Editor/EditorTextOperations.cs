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
public static partial class EditorTextOperations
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

    private static bool HasComment(string content, out int indent)
    {
        indent = content.Length - content.TrimStart().Length;
        return content.AsSpan(indent).StartsWith(CommentPrefix, StringComparison.Ordinal);
    }
}
