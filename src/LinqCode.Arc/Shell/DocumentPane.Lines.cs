using System.ComponentModel;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Editor;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Layout;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    /// <summary>截图脚本用：光标所在行的文本（下钻是不是真的插进去了，只有读回文本能证明）。</summary>
    internal string CaretLineText
    {
        get
        {
            var document = EditorBox.Document;
            var line = document.GetLineByOffset(Math.Clamp(EditorBox.CaretOffset, 0, document.TextLength));
            return document.GetText(line.Offset, line.Length);
        }
    }

    /// <summary>复制当前选中的整行（无选区时复制光标所在行），并把副本选中。</summary>
    public void DuplicateSelectedLines()
    {
        var document = EditorBox.Document;
        var (first, last) = SelectedLineRange();
        var start = document.GetLineByNumber(first).Offset;
        var end = document.GetLineByNumber(last).EndOffset;
        var block = document.GetText(start, end - start);
        var newline = DetectNewLine();

        using (document.RunUpdate())
        {
            document.Insert(end, newline + block);
        }

        EditorBox.Select(end + newline.Length, block.Length);
        EditorBox.Focus();
    }

    /// <summary>把选中的整行上移（-1）或下移（+1）；已经在顶/底时不动。</summary>
    public void MoveSelectedLines(int direction)
    {
        var document = EditorBox.Document;
        var (first, last) = SelectedLineRange();
        var blockStart = document.GetLineByNumber(first).Offset;
        var blockEnd = document.GetLineByNumber(last).EndOffset;
        var block = document.GetText(blockStart, blockEnd - blockStart);
        var newline = DetectNewLine();

        if (direction < 0)
        {
            if (first <= 1)
            {
                return;
            }

            var previous = document.GetLineByNumber(first - 1);
            var previousText = document.GetText(previous.Offset, previous.Length);
            using (document.RunUpdate())
            {
                document.Replace(previous.Offset, blockEnd - previous.Offset, block + newline + previousText);
            }

            EditorBox.Select(previous.Offset, block.Length);
        }
        else
        {
            if (last >= document.LineCount)
            {
                return;
            }

            var next = document.GetLineByNumber(last + 1);
            var nextText = document.GetText(next.Offset, next.Length);
            using (document.RunUpdate())
            {
                document.Replace(blockStart, next.EndOffset - blockStart, nextText + newline + block);
            }

            EditorBox.Select(blockStart + nextText.Length + newline.Length, block.Length);
        }

        EditorBox.Focus();
    }

    /// <summary>把选中行包进花括号（Ctrl+B）：块内右移 4 空格，花括号与块最浅缩进对齐。</summary>
    public void BracifyLines()
    {
        var document = EditorBox.Document;
        var (first, last) = SelectedLineRange();
        var start = document.GetLineByNumber(first).Offset;
        var end = document.GetLineByNumber(last).EndOffset;
        var newline = DetectNewLine();

        var indent = int.MaxValue;
        for (var number = first; number <= last; number++)
        {
            var content = document.GetText(document.GetLineByNumber(number).Offset, document.GetLineByNumber(number).Length);
            if (!string.IsNullOrWhiteSpace(content))
            {
                indent = Math.Min(indent, content.Length - content.TrimStart().Length);
            }
        }

        if (indent == int.MaxValue)
        {
            indent = 0;
        }

        var pad = new string(' ', indent);
        var inner = new StringBuilder();
        for (var number = first; number <= last; number++)
        {
            var content = document.GetText(document.GetLineByNumber(number).Offset, document.GetLineByNumber(number).Length);
            inner.Append(string.IsNullOrWhiteSpace(content) ? string.Empty : "    " + content);
            if (number < last)
            {
                inner.Append(newline);
            }
        }

        var replacement = pad + "{" + newline + inner + newline + pad + "}";
        using (document.RunUpdate())
        {
            document.Replace(start, end - start, replacement);
        }

        EditorBox.Select(start + pad.Length + 1 + newline.Length, inner.Length);
        EditorBox.Focus();
    }

    /// <summary>整行注释开关：全部已注释就取消，否则补上 <c>// </c>。</summary>
    public void ToggleComment() => ApplyComment(force: null);

    public void CommentLines() => ApplyComment(force: true);

    public void UncommentLines() => ApplyComment(force: false);

    private void ApplyComment(bool? force)
    {
        var document = EditorBox.Document;
        var (first, last) = SelectedLineRange();
        var lines = new List<AvaloniaEdit.Document.DocumentLine>(last - first + 1);
        for (var number = first; number <= last; number++)
        {
            lines.Add(document.GetLineByNumber(number));
        }

        var allCommented = lines
            .Where(line => line.Length > 0)
            .All(line => document.GetText(line.Offset, line.Length).TrimStart().StartsWith("//", StringComparison.Ordinal));
        var comment = force ?? !allCommented;

        using (document.RunUpdate())
        {
            // 从后往前改：插入/删除不会让前面还没处理的行偏移失效。
            for (var index = lines.Count - 1; index >= 0; index--)
            {
                var line = lines[index];
                if (line.Length == 0)
                {
                    continue;
                }

                var content = document.GetText(line.Offset, line.Length);
                var indent = content.Length - content.TrimStart().Length;
                var commented = content.TrimStart().StartsWith("//", StringComparison.Ordinal);

                if (comment && !commented)
                {
                    document.Insert(line.Offset + indent, "// ");
                }
                else if (!comment && commented)
                {
                    var remove = indent + 2 < content.Length && content[indent + 2] == ' ' ? 3 : 2;
                    document.Remove(line.Offset + indent, remove);
                }
            }
        }

        EditorBox.Focus();
    }

    private (int First, int Last) SelectedLineRange()
    {
        var document = EditorBox.Document;
        var start = Math.Clamp(EditorBox.SelectionStart, 0, document.TextLength);
        var length = Math.Clamp(EditorBox.SelectionLength, 0, document.TextLength - start);
        var first = document.GetLineByOffset(start).LineNumber;
        var last = length == 0
            ? first
            : document.GetLineByOffset(Math.Max(start, start + length - 1)).LineNumber;
        return (first, last);
    }

    private string DetectNewLine()
    {
        var text = EditorBox.Text;
        var index = text.IndexOf('\n');
        return index > 0 && text[index - 1] == '\r' ? "\r\n" : "\n";
    }

}
