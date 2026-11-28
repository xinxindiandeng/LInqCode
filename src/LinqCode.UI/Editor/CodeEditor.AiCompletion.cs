using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Snippets;
using LinqCode.Core.Text;
using TextSearch = LinqCode.Core.Text.TextSearch;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Editor;

public partial class CodeEditor
{
    // ---- AI 内联补全（幽灵文本） ----

    /// <summary>
    /// 显式请求一次补全（Ctrl+Alt+Space）。不做键入触发：补全要花钱、要等网络，
    /// 由用户按键决定何时要建议，比"打字就请求"更可控。
    /// </summary>
    private void RequestAiCompletion()
    {
        var port = AiCompletion;
        if (port is null)
        {
            return;
        }

        var script = EditorBox.Text;
        if (string.IsNullOrWhiteSpace(script))
        {
            return;
        }

        HideAiCompletion();
        var offset = EditorBox.CaretOffset;
        var cts = new CancellationTokenSource();
        _aiCompletionCts = cts;
        _ = LoadAiCompletionAsync(port, new AiInlineCompletionRequest(script, offset), offset, cts);
    }

    private async Task LoadAiCompletionAsync(
        IAiInlineCompletion port,
        AiInlineCompletionRequest request,
        int offset,
        CancellationTokenSource cts)
    {
        string? text;
        try
        {
            text = await port.CompleteAsync(request, cts.Token);
        }
        catch (Exception)
        {
            return;
        }

        // 等待期间用户已经移动光标/继续输入：这份建议作废。
        if (cts.IsCancellationRequested || EditorBox.CaretOffset != offset)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _pendingAiCompletion = text.TrimEnd();
        ShowAiCompletionPopup();
    }

    /// <summary>把建议叠在插入符左上，视觉上就是“接着光标写下去”的淡字。</summary>
    private void ShowAiCompletionPopup()
    {
        if (_pendingAiCompletion is not { Length: > 0 } text)
        {
            return;
        }

        var caret = EditorBox.TextArea.Caret;
        var view = EditorBox.TextArea.TextView;
        var visual = view.GetVisualPosition(
            new TextViewPosition(caret.Line, caret.Column),
            VisualYPosition.LineTop);

        if (double.IsNaN(visual.X) || double.IsNaN(visual.Y) ||
            double.IsInfinity(visual.X) || double.IsInfinity(visual.Y))
        {
            return;
        }

        var point = view.TranslatePoint(visual, EditorBox);
        _aiCompletionPopup.Show(EditorBox, point, text, EditorBox.FontSize, EditorBox.FontFamily);
    }

    private void AcceptAiCompletion()
    {
        var text = _pendingAiCompletion;
        HideAiCompletion();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var offset = Math.Clamp(EditorBox.CaretOffset, 0, EditorBox.Document.TextLength);
        EditorBox.Document.Insert(offset, text);
        EditorBox.CaretOffset = offset + text.Length;
        EditorBox.Focus();
    }

    private void HideAiCompletion()
    {
        _pendingAiCompletion = null;
        _aiCompletionPopup.Hide();
        if (_aiCompletionCts is { } cts)
        {
            _aiCompletionCts = null;
            cts.Cancel();
            cts.Dispose();
        }
    }

}
