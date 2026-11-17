using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Lp.Abstractions.Ai;
using Lp.UI.Localization;
using Lp.UI.Themes;

namespace Lp.UI.Dialogs;

/// <summary>AI 面板只依赖 Abstractions 契约；提案接受由 IAiEditApplier 校验版本与哈希。</summary>
public partial class AiAssistantDialog : Window, IDisposable
{
    private const int MaxHistory = 40;

    private readonly IAiAssistant _assistant;
    private readonly IAiEditApplier? _edits;
    private readonly IAiSettingsService? _settings;
    private readonly IAiSkillCatalog? _skills;
    private readonly IAiMemoryStore? _memory;
    private readonly IAiMcpService? _mcp;
    private readonly IAiMcpSettingsService? _mcpSettings;
    private readonly AiChatSessionController _sessionController;
    private readonly IAiContextProvider? _context;
    private readonly CompositeFormat _proposalFormat;
    private readonly CompositeFormat _deleteConfirmFormat;
    private readonly string _sessionItemFormat;
    private readonly string _sessionHeaderFormat;
    private readonly List<AiChatMessage> _history = [];
    private CancellationTokenSource? _cancellation;
    private AiEditProposal? _proposal;
    private Paragraph? _assistantParagraph;
    private StringBuilder _assistantText = new();
    private readonly StringBuilder _streamPending = new();
    private readonly StringBuilder _reasonPending = new();
    private long _lastStreamFlush;
    private Paragraph? _reasoningParagraph;
    private string? _lastUserMessage;
    private string? _documentId;
    private string? _documentTitle;
    private bool _busy;
    private bool _suppressSessionSelection;
    private string? _initialPrompt;

    public AiAssistantDialog(
        IAiAssistant assistant,
        IAiEditApplier? edits,
        IAiSettingsService? settings = null,
        IAiSkillCatalog? skills = null,
        IAiMemoryStore? memory = null,
        IAiChatSessionStore? sessions = null,
        IAiContextProvider? context = null,
        IAiMcpService? mcp = null,
        IAiMcpSettingsService? mcpSettings = null,
        string? initialPrompt = null)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _assistant = assistant;
        _edits = edits;
        _settings = settings;
        _skills = skills;
        _memory = memory;
        _sessionController = new AiChatSessionController(sessions);
        _context = context;
        _mcp = mcp;
        _mcpSettings = mcpSettings;
        _initialPrompt = initialPrompt;
        _proposalFormat = CompositeFormat.Parse(
            L("Dialog.AI.Proposal", "Edit proposal ({0} hunks)"));
        _sessionItemFormat = L("Dialog.AI.SessionItemFormat", "{0:MM-dd HH:mm} · {1} turns");
        _sessionHeaderFormat = L("Dialog.AI.SessionHeaderFormat", "{0} · {1} turns");
        _deleteConfirmFormat = CompositeFormat.Parse(
            L("Dialog.AI.SessionDeleteConfirm", "Delete \"{0}\"? This cannot be undone."));
        if (_edits is not null)
        {
            _edits.ProposalReady += OnProposalReady;
        }

        // 没有 MCP 配置端口时按钮直接隐藏：点开一个空对话框只会让人以为功能坏了。
        McpButton.Visibility = _mcpSettings is null ? Visibility.Collapsed : Visibility.Visible;

        // 没有会话端口时整个侧栏收起，而不是留一块永远为空的列表。
        if (!_sessionController.IsEnabled)
        {
            SessionsPane.Visibility = Visibility.Collapsed;
            SessionsColumn.Width = new GridLength(0);
            SessionsGapColumn.Width = new GridLength(0);
        }

        Closed += OnClosed;
        Loaded += OnLoaded;
        AddWelcome();
        UpdateSessionHeader(session: null);
        UpdateButtons();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        InputBox.Focus();
        await RestoreSessionAsync().ConfigureAwait(true);
        await RefreshSessionsAsync().ConfigureAwait(true);
        if (_initialPrompt is { Length: > 0 } prompt)
        {
            _initialPrompt = null;
            InputBox.Text = prompt;
            await SendAsync(prompt, addUserMessage: true).ConfigureAwait(true);
        }
    }

    /// <summary>已有助手窗口时的补问入口：空闲就直接发送，忙时先放进输入框。</summary>
    public void SubmitPrompt(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt))
        {
            InputBox.Focus();
            return;
        }

        InputBox.Text = prompt;
        if (_busy)
        {
            return;
        }

        _ = SendAsync(prompt.Trim(), addUserMessage: true);
    }

    private static string L(string key, string fallback) =>
        LocalizationHub.Current?[key] ?? fallback;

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

    /// <summary>清空对话区与相关的流式状态；正文与历史必须一起清，否则重发会重复上一轮。</summary>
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
        StatusText.Text = string.Empty;
        AddWelcome();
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
        StatusText.Text = string.Empty;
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

        ScrollToEnd();
    }

    private void RenderAssistantMessage(string text)
    {
        TranscriptDocument.Blocks.Add(new Paragraph(new Run(L("Dialog.AI.Assistant", "Assistant")))
        {
            Margin = new Thickness(0, 8, 0, 2),
            FontWeight = FontWeights.SemiBold,
            Foreground = AccentBrush,
        });
        var placeholder = new Paragraph(new Run(text)) { Margin = new Thickness(0, 2, 0, 8) };
        TranscriptDocument.Blocks.Add(placeholder);
        AiMarkdownRenderer.Replace(TranscriptDocument, placeholder, text);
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

    private void AddWelcome()
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 8) };
        paragraph.Inlines.Add(new Run(L("Dialog.AI.Welcome", "Ask about the current script, schema, or samples."))
        {
            Foreground = MutedBrush,
            FontStyle = FontStyles.Italic,
        });
        TranscriptDocument.Blocks.Add(paragraph);
    }

    private void AddUserMessage(string message)
    {
        var label = new Paragraph(new Run(L("Dialog.AI.You", "You")))
        {
            Margin = new Thickness(0, 8, 0, 2),
            FontWeight = FontWeights.SemiBold,
            Foreground = AccentBrush,
        };
        var body = new Paragraph(new Run(message))
        {
            Margin = new Thickness(0, 0, 0, 6),
            Padding = new Thickness(8, 6, 8, 6),
            Background = SubtleBrush,
        };
        TranscriptDocument.Blocks.Add(label);
        TranscriptDocument.Blocks.Add(body);
        ScrollToEnd();
    }

    private Paragraph AddStreamingParagraph()
    {
        var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 8) };
        TranscriptDocument.Blocks.Add(paragraph);
        return paragraph;
    }

    /// <summary>流式 delta 合并：40ms 内的 token 只改一次 FlowDocument 并滚一次，
    /// 避免逐 token Inlines.Add 引发的长回答重排卡顿。</summary>
    private void AppendStreaming(string text)
    {
        _streamPending.Append(text);
        if (Environment.TickCount64 - _lastStreamFlush >= 40)
        {
            FlushStreamBuffers();
        }
    }

    private void AppendReasoning(string text)
    {
        _reasonPending.Append(text);
        if (Environment.TickCount64 - _lastStreamFlush >= 40)
        {
            FlushStreamBuffers();
        }
    }

    private void FlushStreamBuffers()
    {
        _lastStreamFlush = Environment.TickCount64;
        var changed = false;
        if (_streamPending.Length > 0)
        {
            _assistantParagraph ??= AddStreamingParagraph();
            _assistantParagraph.Inlines.Add(new Run(_streamPending.ToString()));
            _streamPending.Clear();
            changed = true;
        }

        if (_reasonPending.Length > 0)
        {
            EnsureReasoningParagraph().Inlines.Add(new Run(_reasonPending.ToString()));
            _reasonPending.Clear();
            changed = true;
        }

        if (changed)
        {
            ScrollToEnd();
        }
    }

    private Paragraph EnsureReasoningParagraph()
    {
        if (_reasoningParagraph is not null)
        {
            return _reasoningParagraph;
        }

        var paragraph = new Paragraph
        {
            Margin = new Thickness(0, 4, 0, 4),
            FontStyle = FontStyles.Italic,
            Foreground = MutedBrush,
        };
        paragraph.Inlines.Add(new Run(L("Dialog.AI.Reasoning", "Reasoning") + ": "));
        if (_assistantParagraph is not null)
        {
            TranscriptDocument.Blocks.InsertBefore(_assistantParagraph, paragraph);
        }
        else
        {
            TranscriptDocument.Blocks.Add(paragraph);
        }

        _reasoningParagraph = paragraph;
        return paragraph;
    }

    private void ResetStreamBuffers()
    {
        _streamPending.Clear();
        _reasonPending.Clear();
        _lastStreamFlush = Environment.TickCount64;
    }

    private void AddTimelineLine(string text, Brush brush)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 2, 0, 2),
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            Foreground = brush,
        };
        TranscriptDocument.Blocks.Add(paragraph);
        ScrollToEnd();
    }

    private void AddErrorLine(string text)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 4, 0, 4),
            Foreground = ErrorBrush,
        };
        TranscriptDocument.Blocks.Add(paragraph);
        ScrollToEnd();
    }

    private void RenderAssistantMarkdown()
    {
        if (_assistantParagraph is null)
        {
            return;
        }

        AiMarkdownRenderer.Replace(TranscriptDocument, _assistantParagraph, _assistantText.ToString());
        _assistantParagraph = null;
        ScrollToEnd();
    }

    private void ScrollToEnd() => TranscriptView.ScrollToEnd();

    private void OnProposalReady(object? sender, AiEditProposal proposal)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.InvokeAsync(() => ShowProposal(proposal));
            return;
        }

        ShowProposal(proposal);
    }

    private void ShowProposal(AiEditProposal proposal)
    {
        _proposal = proposal;
        ProposalTitle.Text = string.Format(
            System.Globalization.CultureInfo.CurrentCulture,
            _proposalFormat,
            proposal.Hunks.Count);
        var diff = new StringBuilder();
        foreach (var hunk in proposal.Hunks.Take(10))
        {
            diff.Append("@@ -").Append(hunk.OldStart).Append(',').Append(hunk.OldLength)
                .Append(" +").Append(hunk.NewStart).Append(',').Append(hunk.NewLength)
                .AppendLine(" @@");
            foreach (var line in hunk.OldText.Split('\n').Where(line => line.Length > 0))
            {
                diff.Append('-').AppendLine(line);
            }

            foreach (var line in hunk.NewText.Split('\n').Where(line => line.Length > 0))
            {
                diff.Append('+').AppendLine(line);
            }
        }

        ProposalDiff.Text = diff.ToString();
        ProposalPanel.Visibility = Visibility.Visible;
        UpdateButtons();
    }

    private async void OnAcceptClick(object sender, RoutedEventArgs e)
    {
        if (_edits is null || _proposal is null)
        {
            return;
        }

        var result = await _edits.AcceptAsync(_proposal, CancellationToken.None);
        if (result.Applied)
        {
            AddTimelineLine(L("Dialog.AI.Applied", "Proposal applied."), AccentBrush);
        }
        else
        {
            AddErrorLine(L("Dialog.AI.Stale", "The document changed; regenerate the proposal."));
        }

        ClearProposal();
    }

    private void OnRejectClick(object sender, RoutedEventArgs e)
    {
        if (_edits is not null && _proposal is not null)
        {
            _edits.Reject(_proposal);
        }

        ClearProposal();
    }

    private void ClearProposal()
    {
        _proposal = null;
        ProposalPanel.Visibility = Visibility.Collapsed;
        UpdateButtons();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
        {
            StatusText.Text = L("Dialog.AI.Unavailable", "AI module is not available.");
            return;
        }

        new AiSettingsDialog(_settings) { Owner = this }.ShowDialog();
    }

    private void OnSkillsClick(object sender, RoutedEventArgs e)
    {
        if (_skills is null)
        {
            StatusText.Text = L("Dialog.AI.Unavailable", "AI module is not available.");
            return;
        }

        new AiSkillsDialog(_skills) { Owner = this }.ShowDialog();
    }

    private void OnMemoryClick(object sender, RoutedEventArgs e)
    {
        if (_memory is null)
        {
            StatusText.Text = L("Dialog.AI.Unavailable", "AI module is not available.");
            return;
        }

        new AiMemoryDialog(_memory) { Owner = this }.ShowDialog();
    }

    private void OnMcpClick(object sender, RoutedEventArgs e) => OpenMcpDialog();

    /// <summary>MCP 管理入口；没有配置端口时只提示不可用，不开空对话框。</summary>
    private void OpenMcpDialog()
    {
        if (_mcpSettings is null)
        {
            StatusText.Text = L("Dialog.AI.Unavailable", "AI module is not available.");
            return;
        }

        new AiMcpDialog(_mcpSettings, _mcp) { Owner = this }.ShowDialog();
    }

    private void UpdateButtons()
    {
        SendButton.IsEnabled = !_busy && !string.IsNullOrWhiteSpace(InputBox.Text);
        CancelButton.IsEnabled = _busy;
        AcceptButton.IsEnabled = !_busy && _proposal is not null;
        RejectButton.IsEnabled = !_busy && _proposal is not null;
        InputBox.IsEnabled = !_busy;
        BusyBar.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        UpdateSessionButtons();
    }

    private static string Truncate(string text, int limit) =>
        text.Length <= limit ? text : text[..limit] + "…";

    private Brush AccentBrush => FindBrush("AccentBrush", Brushes.SteelBlue);

    private Brush MutedBrush => FindBrush("MutedForegroundBrush", Brushes.Gray);

    private Brush ErrorBrush => FindBrush("ErrorBrush", Brushes.IndianRed);

    private Brush SubtleBrush => FindBrush("AccentSubtleBrush", Brushes.Transparent);

    private Brush FindBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;

    private void OnClosed(object? sender, EventArgs e)
    {
        Dispose();
        if (_edits is not null)
        {
            _edits.ProposalReady -= OnProposalReady;
        }
    }

    public void Dispose()
    {
        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _cancellation = null;
        GC.SuppressFinalize(this);
    }
}

/// <summary>轻量 Markdown 渲染：标题、列表、引用、行内强调与代码块；不创建超链接，避免外部内容触发导航。</summary>
internal static class AiMarkdownRenderer
{
    public static void Replace(FlowDocument document, Paragraph placeholder, string text)
    {
        var last = (Block)placeholder;
        var blocks = Parse(document, text);
        foreach (var block in blocks)
        {
            document.Blocks.InsertAfter(last, block);
            last = block;
        }

        document.Blocks.Remove(placeholder);
    }

    private static List<Block> Parse(FlowDocument document, string text)
    {
        var blocks = new List<Block>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var paragraphLines = new List<string>();
        var code = new List<string>();
        var inCode = false;

        void FlushParagraph()
        {
            if (paragraphLines.Count == 0)
            {
                return;
            }

            var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 6) };
            for (var index = 0; index < paragraphLines.Count; index++)
            {
                if (index > 0)
                {
                    paragraph.Inlines.Add(new LineBreak());
                }

                AppendInline(paragraph, paragraphLines[index], document);
            }

            blocks.Add(paragraph);
            paragraphLines.Clear();
        }

        foreach (var line in lines)
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (inCode)
                {
                    blocks.Add(CodeBlock(string.Join('\n', code), document));
                    code.Clear();
                    inCode = false;
                }
                else
                {
                    FlushParagraph();
                    inCode = true;
                }

                continue;
            }

            if (inCode)
            {
                code.Add(line);
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                FlushParagraph();
                continue;
            }

            var trimmed = line.TrimStart();
            if (trimmed.StartsWith('#'))
            {
                FlushParagraph();
                var level = trimmed.TakeWhile(character => character == '#').Count();
                var heading = new Paragraph(new Run(trimmed[level..].Trim()))
                {
                    Margin = new Thickness(0, 8, 0, 4),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = level <= 1 ? 16 : level == 2 ? 14.5 : 13,
                };
                blocks.Add(heading);
                continue;
            }

            if (trimmed.StartsWith("> ", StringComparison.Ordinal))
            {
                FlushParagraph();
                var quote = new Paragraph(new Run(trimmed[2..]))
                {
                    Margin = new Thickness(8, 2, 0, 4),
                    Padding = new Thickness(8, 2, 4, 2),
                    BorderBrush = FindBrush(document, "MutedForegroundBrush", Brushes.Gray),
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    Foreground = FindBrush(document, "MutedForegroundBrush", Brushes.Gray),
                };
                blocks.Add(quote);
                continue;
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal) ||
                trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                FlushParagraph();
                var item = new Paragraph { Margin = new Thickness(12, 1, 0, 1) };
                item.Inlines.Add(new Run("• "));
                AppendInline(item, trimmed[2..], document);
                blocks.Add(item);
                continue;
            }

            paragraphLines.Add(line);
        }

        if (inCode)
        {
            blocks.Add(CodeBlock(string.Join('\n', code), document));
        }

        FlushParagraph();
        if (blocks.Count == 0)
        {
            blocks.Add(new Paragraph(new Run(string.Empty)));
        }

        return blocks;
    }

    private static Paragraph CodeBlock(string text, FlowDocument document)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            Padding = new Thickness(8),
            Margin = new Thickness(0, 4, 0, 6),
            Background = FindBrush(document, "PanelBrush", Brushes.Transparent),
            BorderBrush = FindBrush(document, "BorderBrush", Brushes.Gray),
            BorderThickness = new Thickness(1),
        };
        return paragraph;
    }

    private static void AppendInline(Paragraph paragraph, string text, FlowDocument document)
    {
        var index = 0;
        while (index < text.Length)
        {
            if (text[index] == '`')
            {
                var end = text.IndexOf('`', index + 1);
                if (end > index)
                {
                    paragraph.Inlines.Add(new Run(text[(index + 1)..end])
                    {
                        FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                        Background = FindBrush(document, "PanelBrush", Brushes.Transparent),
                    });
                    index = end + 1;
                    continue;
                }
            }

            if (index + 1 < text.Length && text[index] == '*' && text[index + 1] == '*')
            {
                var end = text.IndexOf("**", index + 2, StringComparison.Ordinal);
                if (end > index)
                {
                    paragraph.Inlines.Add(new Bold(new Run(text[(index + 2)..end])));
                    index = end + 2;
                    continue;
                }
            }

            if (text[index] == '*')
            {
                var end = text.IndexOf('*', index + 1);
                if (end > index)
                {
                    paragraph.Inlines.Add(new Italic(new Run(text[(index + 1)..end])));
                    index = end + 1;
                    continue;
                }
            }

            var next = text.IndexOfAny(['`', '*'], index);
            if (next < 0)
            {
                paragraph.Inlines.Add(new Run(text[index..]));
                break;
            }

            if (next == index)
            {
                next++;
            }

            paragraph.Inlines.Add(new Run(text[index..next]));
            index = next;
        }
    }

    private static Brush FindBrush(FrameworkContentElement element, string key, Brush fallback) =>
        element.TryFindResource(key) as Brush ?? fallback;
}