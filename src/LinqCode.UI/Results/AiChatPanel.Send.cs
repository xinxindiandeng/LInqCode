using System.Text;
using System.Windows;
using System.Windows.Documents;
using LinqCode.Abstractions.Ai;

namespace LinqCode.UI.Results;

// 一次提问的完整流程：取文档上下文 → 流式接收 → 落历史 → 持久化。
// 「切标签后别把旧答案写进新文档」靠 CaptureDocumentContextAsync 在提问前抓一次 _documentId。
public partial class AiChatPanel
{
    private async Task SendAsync(string message, bool addUserMessage)
    {
        if (_busy || message.Length == 0)
        {
            return;
        }

        if (_assistant is null)
        {
            SetStatus(L("Dialog.AI.Unavailable", "AI is not configured."));
            return;
        }

        InputBox.Clear();
        if (addUserMessage)
        {
            AddUserMessage(message);
        }

        await CaptureDocumentContextAsync().ConfigureAwait(true);
        _lastUserMessage = message;
        RetryButton.Visibility = Visibility.Collapsed;
        _reasoningParagraph = null;
        _assistantText = new StringBuilder();
        ResetStreamBuffers();
        _assistantParagraph = AddStreamingParagraph();
        _busy = true;
        SetStatus(L("Dialog.AI.Working", "Generating…"));
        UpdateButtons();
        var answered = false;
        using var cancellation = new CancellationTokenSource();
        _cancelActive = cancellation.Cancel;
        try
        {
            var request = new AiChatRequest(
                message,
                History: _history.Count == 0 ? null : _history.ToArray(),
                IncludeSelection: IncludeSelectionBox.IsChecked == true,
                IncludeLastRun: IncludeLastRunBox.IsChecked == true);
            await foreach (var item in _assistant.SendAsync(request, cancellation.Token))
            {
                switch (item)
                {
                    case AiTextDelta delta:
                        _assistantText.Append(delta.Text);
                        AppendStreaming(delta.Text);
                        break;
                    case AiReasoningDelta reasoning:
                        AppendReasoning(reasoning.Text);
                        break;
                    case AiToolCallEvent tool:
                        AddTimelineLine(
                            $"[tool] {tool.ToolName} {Truncate(tool.ArgumentsJson, 240)}",
                            MutedBrush);
                        break;
                    case AiToolResultEvent result:
                        AddTimelineLine(
                            $"[{(result.Success ? "ok" : "failed")}] {result.ToolName}: " +
                            Truncate(result.Summary, 240),
                            result.Success ? MutedBrush : ErrorBrush);
                        break;
                    case AiFailed failed:
                        AddErrorLine($"Error ({failed.ErrorCode}): {failed.Message}");
                        RetryButton.Visibility = Visibility.Visible;
                        break;
                    case AiCompleted:
                        answered = true;
                        break;
                }
            }

            if (_assistantText.Length > 0)
            {
                var answer = _assistantText.ToString();
                FlushStreamBuffers();
                RenderAssistantMarkdown();
                _history.Add(new AiChatMessage("user", message));
                _history.Add(new AiChatMessage("assistant", answer));
                if (_history.Count > MaxHistory)
                {
                    _history.RemoveRange(0, _history.Count - MaxHistory);
                }

                await PersistAsync(message, answer).ConfigureAwait(true);
            }
            else if (answered)
            {
                AddTimelineLine(L("Dialog.AI.NoAnswer", "(no answer)"), MutedBrush);
            }
        }
        catch (OperationCanceledException)
        {
            AddTimelineLine(L("Dialog.AI.Cancelled", "Cancelled."), MutedBrush);
        }
        catch (Exception exception)
        {
            AddErrorLine($"Error: {exception.Message}");
            RetryButton.Visibility = Visibility.Visible;
        }
        finally
        {
            _cancelActive = null;
            _busy = false;
            if (_assistantParagraph is not null && _assistantText.Length == 0)
            {
                TranscriptDocument.Blocks.Remove(_assistantParagraph);
                _assistantParagraph = null;
            }

            SetStatus(string.Empty);
            UpdateButtons();
        }
    }

    /// <summary>会话按文档归档；提问前取一次标识，避免切标签后把旧答案写进新文档。</summary>
    private async Task CaptureDocumentContextAsync()
    {
        if (_context is null)
        {
            return;
        }

        try
        {
            var snapshot = await _context
                .GetSnapshotAsync(includeSelection: false, includeLastRun: false, CancellationToken.None)
                .ConfigureAwait(true);
            _documentId = snapshot.DocumentId ?? _documentId;
            _documentTitle = snapshot.DocumentTitle ?? _documentTitle;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus(exception.Message);
        }
    }
}