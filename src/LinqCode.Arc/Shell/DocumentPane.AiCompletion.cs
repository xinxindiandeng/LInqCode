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
using LinqCode.Abstractions.Ai;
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
    /// <summary>显式请求一次补全：补全要等网络，由用户按键决定何时要建议。</summary>
    private void RequestAiCompletion()
    {
        var port = _document?.InlineCompletion;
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
            text = await port.CompleteAsync(request, cts.Token).ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (cts.IsCancellationRequested || EditorBox.CaretOffset != offset)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _pendingAiCompletion = text.TrimEnd();
        ShowAiCompletionGhost();
    }

    private void ShowAiCompletionGhost()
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
        if (!double.IsFinite(visual.X) || !double.IsFinite(visual.Y))
        {
            return;
        }

        var point = view.TranslatePoint(visual, AiCompletionLayer);
        if (point is null)
        {
            return;
        }

        AiCompletionText.Text = text;
        Canvas.SetLeft(AiCompletionGhost, Math.Max(0, point.Value.X));
        Canvas.SetTop(AiCompletionGhost, Math.Max(0, point.Value.Y));
        AiCompletionGhost.IsVisible = true;
    }

    private void AcceptAiCompletion()
    {
        var text = _pendingAiCompletion;
        HideAiCompletion();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var document = EditorBox.Document;
        var offset = Math.Clamp(EditorBox.CaretOffset, 0, document.TextLength);
        document.Insert(offset, text);
        EditorBox.CaretOffset = Math.Min(document.TextLength, offset + text.Length);
        EditorBox.Focus();
    }

    private void HideAiCompletion()
    {
        _pendingAiCompletion = null;
        AiCompletionGhost.IsVisible = false;
        if (_aiCompletionCts is { } cts)
        {
            _aiCompletionCts = null;
            cts.Cancel();
            cts.Dispose();
        }
    }

}
