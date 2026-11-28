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
    private async void OnNewChatClick(object sender, RoutedEventArgs e)
    {
        _cancellation?.Cancel();
        ClearTranscript();

        // 新建会话不立刻落盘：空会话没有价值，等第一条消息到了再创建。
        if (_sessionController.IsEnabled)
        {
            try
            {
                await _sessionController.ResetAsync(CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                StatusText.Text = exception.Message;
            }
        }

        await RefreshSessionsAsync().ConfigureAwait(true);
        UpdateSessionHeader(session: null);
    }

    /// <summary>重新拉侧栏列表；列表实例会重建，所以刷新期间要压住选中事件。</summary>
    private async Task RefreshSessionsAsync()
    {
        if (!_sessionController.IsEnabled)
        {
            return;
        }

        try
        {
            var entries = await _sessionController
                .ListAsync(L("Dialog.AI.SessionUntitled", "Untitled session"), CancellationToken.None)
                .ConfigureAwait(true);
            var items = entries
                .Select(entry => AiSessionListItem.From(entry, _sessionItemFormat))
                .ToList();

            _suppressSessionSelection = true;
            try
            {
                SessionList.ItemsSource = items;
                SessionList.SelectedItem = items.FirstOrDefault(item => item.IsCurrent);
                SessionsEmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            finally
            {
                _suppressSessionSelection = false;
            }

            UpdateSessionButtons();
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText.Text = exception.Message;
        }
    }

    private void UpdateSessionButtons()
    {
        var hasSelection = SessionList.SelectedItem is AiSessionListItem;
        RenameSessionButton.IsEnabled = hasSelection && !_busy;
        DeleteSessionButton.IsEnabled = hasSelection && !_busy;
    }

    private async void OnSessionSelectionChanged(
        object sender,
        System.Windows.Controls.SelectionChangedEventArgs e)
    {
        UpdateSessionButtons();
        if (_suppressSessionSelection || _busy)
        {
            return;
        }

        if (SessionList.SelectedItem is not AiSessionListItem item ||
            string.Equals(_sessionController.Current?.Id, item.Id, StringComparison.Ordinal))
        {
            return;
        }

        await OpenSessionAsync(item.Id).ConfigureAwait(true);
    }

    /// <summary>切到指定会话：正文按历史重画，活动指针同步挪过去。</summary>
    private async Task OpenSessionAsync(string id)
    {
        try
        {
            var session = await _sessionController.OpenAsync(id, CancellationToken.None).ConfigureAwait(true);
            if (session is null)
            {
                await RefreshSessionsAsync().ConfigureAwait(true);
                return;
            }

            RenderSession(session);
            UpdateSessionHeader(session);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText.Text = exception.Message;
        }
    }

    private async void OnRenameSessionClick(object sender, RoutedEventArgs e)
    {
        if (SessionList.SelectedItem is not AiSessionListItem item)
        {
            return;
        }

        var dialog = new RenameDialog(
            item.Title,
            L("Dialog.AI.SessionRenameTitle", "Rename session"),
            L("Dialog.AI.SessionRenamePrompt", "Session name"))
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var renamed = await _sessionController
                .RenameAsync(item.Id, dialog.NewName, CancellationToken.None)
                .ConfigureAwait(true);
            if (renamed is null)
            {
                StatusText.Text = L("Dialog.AI.SessionNameRequired", "Session name is required.");
                return;
            }

            StatusText.Text = L("Dialog.AI.SessionRenamed", "Session renamed.");
            await RefreshSessionsAsync().ConfigureAwait(true);
            UpdateSessionHeader(_sessionController.Current);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText.Text = exception.Message;
        }
    }

    private async void OnDeleteSessionClick(object sender, RoutedEventArgs e)
    {
        if (SessionList.SelectedItem is not AiSessionListItem item)
        {
            return;
        }

        var dialog = new ConfirmationDialog(
            L("Dialog.AI.SessionDeleteTitle", "Delete session"),
            string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                _deleteConfirmFormat,
                item.Title))
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var wasCurrent = string.Equals(_sessionController.Current?.Id, item.Id, StringComparison.Ordinal);
            await _sessionController.DeleteAsync(item.Id, CancellationToken.None).ConfigureAwait(true);
            if (wasCurrent)
            {
                ClearTranscript();
                UpdateSessionHeader(session: null);
            }

            StatusText.Text = L("Dialog.AI.SessionDeleted", "Session deleted.");
            await RefreshSessionsAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText.Text = exception.Message;
        }
    }

    /// <summary>标题栏：会话标题 + 「文档 · 轮数」，没有会话时退回文档与「新对话」。</summary>
    private void UpdateSessionHeader(AiChatSession? session)
    {
        var documentLabel = string.IsNullOrWhiteSpace(session?.DocumentTitle)
            ? _documentTitle ?? L("Dialog.AI.SessionNoDocument", "No document")
            : session!.DocumentTitle!;
        SessionTitleText.Text = session is null
            ? L("Dialog.AI.NewChat", "New chat")
            : session.Title;
        SessionSubtitleText.Text = session is null
            ? documentLabel
            : string.Format(
                System.Globalization.CultureInfo.CurrentCulture,
                _sessionHeaderFormat,
                documentLabel,
                session.Turns.Count);
    }

    /// <summary>打开面板时恢复活动会话；历史只回放 user/assistant 文本。</summary>
    private async Task RestoreSessionAsync()
    {
        if (!_sessionController.IsEnabled)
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

            UpdateSessionHeader(session);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            StatusText.Text = exception.Message;
        }
    }
}
