using System.ComponentModel;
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
using LinqCode.Core.Text;
using LinqCode.Core.Queries;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

public partial class DocumentPane
{
    // ------------------------------------------------------------------ 编辑动作
    // 菜单动作都转给当前这一个 TextEditor；Undo/Redo/Cut/Copy/Paste 用控件自带实现，
    // 这样撤销栈、剪贴板（Avalonia 的跨平台 Clipboard）和选区行为与键盘操作完全一致。

    public void Undo() => RunEditorAction(() => EditorBox.Undo());

    public void Redo() => RunEditorAction(() => EditorBox.Redo());

    public void Cut() => RunEditorAction(EditorBox.Cut);

    public void Copy() => RunEditorAction(EditorBox.Copy);

    /// <summary>
    /// 把选中的代码复制成 Markdown 围栏块（粘到 StackOverflow / 文档里直接用）。
    /// 返回 false 表示没选中内容，由菜单层提示用户先选中。
    /// </summary>
    /// <remarks>
    /// 写剪贴板复用 <see cref="Platform.AvaloniaClipboardBackend"/>（已处理 Avalonia 12 的 data transfer 形态），
    /// 不在这里重复实现平台细节。
    /// </remarks>
    public bool CopySelectionAsMarkdown()
    {
        var markdown = CodeClipboardText.MarkdownCodeBlock(
            EditorBox.SelectedText,
            CodeClipboardText.LanguageTag(_document?.Kind ?? QueryKind.Statements));
        if (markdown.Length == 0)
        {
            return false;
        }

        new Platform.AvaloniaClipboardBackend().SetText(markdown);
        return true;
    }

    public void Paste() => RunEditorAction(EditorBox.Paste);

    /// <summary>
    /// 把剪贴板文本按 C# 字符串字面量粘贴到光标处（多行文本变成带 <c>\n</c> 的一行）。
    /// 返回 false 表示剪贴板里没有文本。
    /// </summary>
    public bool PasteAsEscapedString()
    {
        var text = new Platform.AvaloniaClipboardBackend().GetText();
        return !string.IsNullOrEmpty(text) && InsertAtCaret(CodeClipboardText.StringLiteral(text));
    }

    public void SelectAll() => RunEditorAction(EditorBox.SelectAll);

    /// <summary>
    /// 在光标处插入一段文本（有选区则替换），插完把光标放到文本末尾。返回是否真的写进去了。
    /// </summary>
    /// <remarks>
    /// 【为什么不是直接 <c>EditorBox.Text +=</c>】那样会把整篇当一次替换：撤销栈只剩一步「全部重写」，
    /// 用户按 Ctrl+Z 想撤掉这次插入，结果连之前的编辑一起没了。
    /// 这里走 <see cref="TextDocument.Replace(int,int,string)"/> 并包成一个撤销组，
    /// 与其他编辑动作（片段展开、整行移动）同一种落地方式。
    /// <para>
    /// 下钻用它把图上的分类带到编辑器：单点插入、可撤销、光标停在插入内容之后，
    /// 用户接着就能敲 <c>==</c> 之类继续写。
    /// </para>
    /// </remarks>
    public bool InsertAtCaret(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var document = EditorBox.Document;
        var start = Math.Clamp(EditorBox.SelectionStart, 0, document.TextLength);
        var length = Math.Clamp(EditorBox.SelectionLength, 0, document.TextLength - start);

        document.UndoStack.StartUndoGroup();
        try
        {
            document.Replace(start, length, text);
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.CaretOffset = Math.Clamp(start + text.Length, 0, document.TextLength);
        EditorBox.Focus();
        return true;
    }

    /// <summary>把选中代码包成 <c>Util.Benchmark(...)</c> 并替换选区；没选中时返回 false。</summary>
    public bool WrapSelectionInBenchmark() =>
        InsertAtCaret(BenchmarkCode.Wrap(EditorBox.SelectedText));

    /// <summary>「添加 XUnit 测试支持」：在文档末尾补 RunTests 入口（已存在则不重复插）。</summary>
    public bool AppendRunTestsHelper()
    {
        var document = EditorBox.Document;
        if (document.Text.Contains("Util.RunTests()", StringComparison.Ordinal))
        {
            return false;
        }

        document.UndoStack.StartUndoGroup();
        try
        {
            document.Insert(document.TextLength, "\n\n" + XunitSupport.HelperSnippet + "\n");
        }
        finally
        {
            document.UndoStack.EndUndoGroup();
        }

        EditorBox.CaretOffset = document.TextLength;
        EditorBox.Focus();
        return true;
    }

    /// <summary>转到指定行（1 基）；越界时收回到文档范围内，不抛异常。</summary>
    public void GoToLine(int line)
    {
        _navigation.Push(EditorBox.CaretOffset);
        var target = Math.Clamp(line, 1, Math.Max(1, LineCount));
        EditorBox.ScrollToLine(target);
        EditorBox.TextArea.Caret.Line = target;
        EditorBox.TextArea.Caret.Column = 1;
        EditorBox.Focus();
    }

    /// <summary>
    /// Ctrl+Shift+Enter：只执行选中的文本。没有选中时给出状态提示，不静默跑整篇——
    /// 「按了没反应」和「跑了整篇」都比一句提示更让人困惑。
    /// </summary>
    public async Task RunSelectionAsync()
    {
        if (_document is not { } document)
        {
            return;
        }

        var selection = EditorBox.SelectedText;
        if (string.IsNullOrWhiteSpace(selection))
        {
            document.ShowStatusHint(ArcLocalizationHub.Current?["Run.SelectionEmpty"] ?? "请先选中要执行的代码");
            return;
        }

        await document.RunSelectionAsync(selection);
    }

    private void RunEditorAction(Action action)
    {
        action();
        EditorBox.Focus();
    }

}
