using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Text;

namespace LinqCode.Arc.Editor;

public sealed partial class SemanticEditor
{
    // ------------------------------------------------------------------ 补全

    private void ScheduleCompletion()
    {
        var version = ++_completionVersion;
        _ = ShowCompletionAfterDelayAsync(version);
    }

    private async Task ShowCompletionAfterDelayAsync(int version)
    {
        await Task.Delay(CompletionDelayMs).ConfigureAwait(true);
        if (version != _completionVersion || _suppressCompletion || _completion is not null)
        {
            return;
        }

        await ShowCompletionAsync(CompletionMode.Auto).ConfigureAwait(true);
    }

    private async Task ShowCompletionAsync(CompletionMode mode)
    {
        if (_document is not { SemanticService: { } service } document || document.IsSqlQuery)
        {
            return;
        }

        var version = ++_completionVersion;
        IReadOnlyList<CompletionItem> items;
        try
        {
            items = await service
                .GetCompletionsAsync(document.CreateSnapshot(), _editor.CaretOffset, CancellationToken.None, mode)
                .ConfigureAwait(true);
        }
        catch (Exception)
        {
            return;
        }

        if (version != _completionVersion)
        {
            return;
        }

        if (items.Count == 0)
        {
            _completion?.Hide();
            return;
        }

        OpenCompletion(items);
    }

    private void OpenCompletion(IReadOnlyList<CompletionItem> items)
    {
        var first = items[0];
        var document = _editor.Document;
        var start = Math.Clamp(first.ReplacementStart, 0, document.TextLength);
        var end = Math.Clamp(start + Math.Max(0, first.ReplacementLength), start, document.TextLength);

        _completion?.Hide();
        var window = new CompletionWindow(_editor.TextArea)
        {
            StartOffset = start,
            EndOffset = end,
            CloseWhenCaretAtBeginning = true,
        };

        // ponytail: 一次最多摆 300 项；语义服务已按 Rank 排好，这里不再二次排序。
        foreach (var item in items.Take(MaxCompletionItems))
        {
            window.CompletionList.CompletionData.Add(new CompletionEntry(item));
        }

        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_completion, window))
            {
                _completion = null;
            }
        };
        window.Show();
        _completion = window;
    }

    /// <summary>补全项适配器：AvaloniaEdit 只认 <see cref="ICompletionData"/>，契约里的字段在这里换掉。</summary>
    private sealed class CompletionEntry(CompletionItem item) : ICompletionData
    {
        public IImage Image => null!;

        public string Text => item.DisplayText;

        public object Content => item.DisplayText;

        public object Description => item.Documentation ?? item.Detail ?? string.Empty;

        public double Priority => -item.Rank;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            textArea.Document.Replace(completionSegment, item.InsertText);
            var caret = item.CaretOffset >= 0
                ? completionSegment.Offset + item.CaretOffset
                : completionSegment.Offset + item.InsertText.Length;
            textArea.Caret.Offset = Math.Clamp(caret, 0, textArea.Document.TextLength);
        }
    }
}
