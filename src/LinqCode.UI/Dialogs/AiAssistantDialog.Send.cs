using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class AiAssistantDialog
{
    private async void OnSendClick(object sender, RoutedEventArgs e) =>
        await SendAsync(InputBox.Text.Trim(), addUserMessage: true).ConfigureAwait(true);

    private async void OnRetryClick(object sender, RoutedEventArgs e)
    {
        if (_lastUserMessage is { Length: > 0 } message)
        {
            await SendAsync(message, addUserMessage: false).ConfigureAwait(true);
        }
    }

    private async void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers is not (ModifierKeys.Shift or ModifierKeys.Control))
        {
            e.Handled = true;
            await SendAsync(InputBox.Text.Trim(), addUserMessage: true).ConfigureAwait(true);
        }
    }

    private void OnInputTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        UpdateButtons();

    private void OnCancelClick(object sender, RoutedEventArgs e) => _cancellation?.Cancel();

    private async Task SendAsync(string message, bool addUserMessage)
    {
        if (_busy || message.Length == 0)
        {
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
        StatusText.Text = L("Dialog.AI.Working", "生成中…");
        UpdateButtons();
        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();
        var answered = false;
        try
        {
            var request = new AiChatRequest(
                message,
                History: _history.Count == 0 ? null : _history.ToArray(),
                IncludeSelection: IncludeSelectionBox.IsChecked == true,
                IncludeLastRun: IncludeLastRunBox.IsChecked == true);
            await foreach (var item in _assistant.SendAsync(request, _cancellation.Token))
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
            _busy = false;
            if (_assistantParagraph is not null && _assistantText.Length == 0)
            {
                TranscriptDocument.Blocks.Remove(_assistantParagraph);
                _assistantParagraph = null;
            }

            StatusText.Text = string.Empty;
            UpdateButtons();
        }
    }

    /// <summary>取一次当前文档标识与标题；会话按它归档，切文档时不会串台。</summary>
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
            StatusText.Text = exception.Message;
        }
    }

    /// <summary>把这一轮问答写回会话文件；标题取第一条用户消息，避免列表里全是 "Session"。</summary>
    private async Task PersistAsync(string userMessage, string assistantText)
    {
        if (!_sessionController.IsEnabled)
        {
            return;
        }

        try
        {
            var saved = await _sessionController
                .AppendAsync(_documentId, _documentTitle, userMessage, assistantText, CancellationToken.None)
                .ConfigureAwait(true);
            if (saved is not null)
            {
                UpdateSessionHeader(saved);
                await RefreshSessionsAsync().ConfigureAwait(true);
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AddTimelineLine(L("Dialog.AI.SaveFailed", "Session not saved: ") + exception.Message, ErrorBrush);
        }
    }
}
