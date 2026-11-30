using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using LinqCode.Abstractions.Ai;

namespace LinqCode.UI.Results;

// 会话按文档归档：恢复、渲染、持久化、清空。
// 恢复只做一次（_sessionRestored），渲染后必须 ScrollToEnd，否则用户以为没反应。
public partial class AiChatPanel
{
    private async Task RestoreSessionAsync()
    {
        if (_sessionController is not { IsEnabled: true } || _history.Count > 0)
        {
            return;
        }

        try
        {
            await CaptureDocumentContextAsync().ConfigureAwait(true);
            var session = await _sessionController
                .RestoreAsync(_documentId, CancellationToken.None)
                .ConfigureAwait(true);
            if (session is { Turns.Count: > 0 })
            {
                RenderSession(session);
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetStatus(exception.Message);
        }
    }

    private void RenderSession(AiChatSession session)
    {
        _history.Clear();
        TranscriptDocument.Blocks.Clear();
        _assistantParagraph = null;
        _reasoningParagraph = null;
        _assistantText = new StringBuilder();
        ResetStreamBuffers();
        _lastUserMessage = null;
        RetryButton.Visibility = Visibility.Collapsed;
        foreach (var turn in session.Turns)
        {
            if (string.Equals(turn.Role, "user", StringComparison.Ordinal))
            {
                AddUserMessage(turn.Content);
                _history.Add(new AiChatMessage("user", turn.Content));
            }
            else
            {
                RenderAssistantMessage(turn.Content);
                _history.Add(new AiChatMessage("assistant", turn.Content));
            }
        }

        if (_history.Count > MaxHistory)
        {
            _history.RemoveRange(0, _history.Count - MaxHistory);
        }

        EmptyHint.Visibility = Visibility.Collapsed;
        ScrollToEnd();
    }

    private async Task PersistAsync(string userMessage, string assistantText)
    {
        if (_sessionController is not { IsEnabled: true })
        {
            return;
        }

        try
        {
            await _sessionController
                .AppendAsync(
                    _documentId,
                    _documentTitle,
                    userMessage,
                    assistantText,
                    CancellationToken.None)
                .ConfigureAwait(true);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            AddTimelineLine(
                L("Dialog.AI.SaveFailed", "Session not saved: ") + exception.Message,
                ErrorBrush);
        }
    }

    private void ClearTranscript()
    {
        _history.Clear();
        TranscriptDocument.Blocks.Clear();
        _assistantParagraph = null;
        _reasoningParagraph = null;
        _assistantText = new StringBuilder();
        ResetStreamBuffers();
        _lastUserMessage = null;
        RetryButton.Visibility = Visibility.Collapsed;
        SetStatus(string.Empty);
        EmptyHint.Visibility = Visibility.Visible;
        ClearProposal();
    }
}