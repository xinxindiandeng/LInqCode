namespace LinqCode.Abstractions.Snippets;

/// <summary>一次片段展开的结果：要写进文档的文本 + 之后的光标/选区。</summary>
public readonly record struct SnippetExpansion(string Text, int CaretOffset, int SelectionStart, int SelectionLength);

/// <summary>
/// 片段展开：按当前行缩进重排多行模板，并把选中文本回填到包围标记处。
/// </summary>
/// <remarks>
/// 只做纯文本计算，不碰任何编辑器类型——两端（WPF/Avalonia）共用同一份排版规则，
/// 也才能用最小单测锁住"缩进与光标落点"这类容易写错又不容易看出来的一半。
/// </remarks>
public static class SnippetText
{
    /// <summary>
    /// 展开片段。<paramref name="indent"/> 是当前行的前导空白；<paramref name="selectedText"/>
    /// 只在包围类片段里有意义（插入类直接忽略）。
    /// </summary>
    public static SnippetExpansion Expand(CodeSnippet snippet, string indent, string selectedText = "")
    {
        ArgumentNullException.ThrowIfNull(snippet);
        indent ??= string.Empty;
        selectedText ??= string.Empty;

        // 模板首行接在插入点后面，不能加缩进；后续行才按当前行缩进对齐。
        var lines = Normalize(snippet.Template).Split('\n');
        for (var index = 1; index < lines.Length; index++)
        {
            if (lines[index].Length > 0)
            {
                lines[index] = indent + lines[index];
            }
        }

        var text = string.Join("\n", lines);

        if (!snippet.IsSurround)
        {
            var caret = text.IndexOf(SnippetCatalog.CaretMark);
            return caret < 0
                ? new SnippetExpansion(text, text.Length, text.Length, 0)
                : new SnippetExpansion(text.Remove(caret, 1), caret, caret, 0);
        }

        var mark = text.IndexOf(SnippetCatalog.SelectionMark);
        if (mark < 0)
        {
            var body = Normalize(selectedText);
            return new SnippetExpansion(text + body, text.Length + body.Length, text.Length, body.Length);
        }

        // 选中文本按标记所在列对齐：多行选区每行都要补到同一列，否则嵌套会歪。
        var lineStart = mark == 0 ? 0 : text.LastIndexOf('\n', mark - 1) + 1;
        var column = mark - lineStart;
        var selection = Normalize(selectedText);
        if (column > 0)
        {
            selection = selection.Replace("\n", "\n" + new string(' ', column));
        }

        text = text.Remove(mark, 1).Insert(mark, selection);
        return new SnippetExpansion(text, mark + selection.Length, mark, selection.Length);
    }

    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n');
}
