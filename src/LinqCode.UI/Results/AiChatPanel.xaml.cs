using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Localization;
using LinqCode.UI.Shell;

namespace LinqCode.UI.Results;

/// <summary>
/// 结果面板里的内嵌 AI 对话。只依赖 Abstractions 端口：流式文本、工具事件、提案校验都复用
/// 完整助手 <see cref="AiAssistantDialog"/> 的同一套服务，不另建第二条 AI 通道。
/// </summary>
public partial class AiChatPanel : UserControl
{
    private const int MaxHistory = 40;

    // _history 只保留 40 条，但 FlowDocument.Blocks 此前只增不减：长会话的布局和内存持续涨。
    private const int MaxTranscriptBlocks = 200;

    private readonly List<AiChatMessage> _history = [];
    private readonly CompositeFormat _proposalFormat;
    private AiPanelServices? _services;
    private IAiAssistant? _assistant;
    private IAiEditApplier? _edits;
    private IAiSettingsService? _settings;
    private IAiContextProvider? _context;
    private AiChatSessionController? _sessionController;
    private Action? _cancelActive;
    private AiEditProposal? _proposal;
    private Paragraph? _assistantParagraph;
    private Paragraph? _reasoningParagraph;
    private StringBuilder _assistantText = new();
    private readonly StringBuilder _streamPending = new();
    private readonly StringBuilder _reasonPending = new();
    private long _lastStreamFlush;
    private string? _lastUserMessage;
    private string? _documentId;
    private string? _documentTitle;
    private bool _busy;
    private bool _attached;
    private bool _sessionRestored;

    public AiChatPanel()
    {
        InitializeComponent();
        _proposalFormat = CompositeFormat.Parse(
            L("Dialog.AI.Proposal", "Edit proposal ({0} hunks)"));
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        UpdateButtons();
    }

    /// <summary>完整助手的入口（会话侧栏、技能、记忆、MCP 都在那边）。</summary>
    public event EventHandler? OpenAssistantRequested;

    public AiPanelServices? Services
    {
        get => _services;
        set
        {
            if (ReferenceEquals(_services, value))
            {
                return;
            }

            Detach();
            _services = value;
            _assistant = value?.Assistant();
            _edits = value?.Edits();
            _settings = value?.Settings();
            _context = value?.Context;
            _sessionController = new AiChatSessionController(value?.Sessions());
            _sessionRestored = false;
            if (IsLoaded)
            {
                Attach();
                _ = RefreshKeyStatusAsync();
                _ = RestoreSessionAsync();
            }

            ApplyAvailability();
        }
    }

    /// <summary>外部快捷入口：填好问题并直接发送；忙时只放入输入框。</summary>
    public void Ask(string? prompt)
    {
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            InputBox.Text = prompt;
            InputBox.CaretIndex = prompt.Length;
            if (!_busy)
            {
                _ = SendAsync(prompt.Trim(), addUserMessage: true);
            }
        }

        InputBox.Focus();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Attach();
        ApplyAvailability();
        await RefreshKeyStatusAsync().ConfigureAwait(true);
        if (!_sessionRestored)
        {
            _sessionRestored = true;
            await RestoreSessionAsync().ConfigureAwait(true);
        }

        InputBox.Focus();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();

    private void Attach()
    {
        if (_attached)
        {
            return;
        }

        if (_edits is not null)
        {
            _edits.ProposalReady += OnProposalReady;
        }

        if (_settings is not null)
        {
            _settings.Changed += OnSettingsChanged;
        }

        _attached = true;
    }

    private void Detach()
    {
        if (!_attached)
        {
            return;
        }

        if (_edits is not null)
        {
            _edits.ProposalReady -= OnProposalReady;
        }

        if (_settings is not null)
        {
            _settings.Changed -= OnSettingsChanged;
        }

        _attached = false;
    }

    private void ApplyAvailability()
    {
        var available = _assistant is not null;
        if (!available && string.IsNullOrWhiteSpace(StatusText.Text))
        {
            SetStatus(L("Dialog.AI.Unavailable", "AI is not configured."));
        }

        UpdateButtons();
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e) => UpdateButtons();

    private async void OnSendClick(object sender, RoutedEventArgs e) =>
        await SendAsync(InputBox.Text.Trim(), addUserMessage: true).ConfigureAwait(true);

    private async void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers is not (ModifierKeys.Shift or ModifierKeys.Control))
        {
            e.Handled = true;
            await SendAsync(InputBox.Text.Trim(), addUserMessage: true).ConfigureAwait(true);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => _cancelActive?.Invoke();

    private async void OnRetryClick(object sender, RoutedEventArgs e)
    {
        if (_lastUserMessage is { Length: > 0 } message)
        {
            await SendAsync(message, addUserMessage: false).ConfigureAwait(true);
        }
    }

    private async void OnNewChatClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        ClearTranscript();
        if (_sessionController is { IsEnabled: true })
        {
            try
            {
                await _sessionController.ResetAsync(CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                SetStatus(exception.Message);
            }
        }
    }

    private void OnOpenAssistantClick(object sender, RoutedEventArgs e) =>
        OpenAssistantRequested?.Invoke(this, EventArgs.Empty);

    private async void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_settings is null)
        {
            SetStatus(L("Dialog.AI.Unavailable", "AI is not configured."));
            return;
        }

        new AiSettingsDialog(_settings) { Owner = Window.GetWindow(this) }.ShowDialog();
        await RefreshKeyStatusAsync().ConfigureAwait(true);
    }

    private void OnQuickPromptClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string action })
        {
            return;
        }

        Ask(action switch
        {
            "explain" => L("Results.Ai.Prompt.Explain", "Explain the latest run output."),
            "fix" => L("Results.Ai.Prompt.Fix", "Diagnose the latest error and suggest a fix."),
            "next" => L("Results.Ai.Prompt.Next", "Suggest the next query to validate."),
            _ => string.Empty,
        });
    }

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

    private async Task RefreshKeyStatusAsync()
    {
        KeyStatusText.Text = string.Empty;
        KeyStatusText.ToolTip = null;
        if (_settings is null)
        {
            return;
        }

        var profile = _settings.Current.ActiveProfile;
        if (profile is null)
        {
            return;
        }

        var present = L("Dialog.AI.KeyPresent", "API key is available.");
        var missing = L("Dialog.AI.KeyMissing", "No API key is available for the active profile.");
        try
        {
            var hasKey = await _settings
                .HasApiKeyAsync(profile.Id, CancellationToken.None)
                .ConfigureAwait(true);
            KeyStatusText.Text = $"{profile.Model} · {(hasKey ? present : missing)}";
            KeyStatusText.Foreground = hasKey ? MutedBrush : ErrorBrush;
            KeyStatusText.ToolTip = hasKey ? present : missing;
        }
        catch (Exception exception)
        {
            KeyStatusText.Text = profile.Model;
            KeyStatusText.ToolTip = exception.Message;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => _ = RefreshKeyStatusAsync());
            return;
        }

        _ = RefreshKeyStatusAsync();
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

    private void AddUserMessage(string message)
    {
        EmptyHint.Visibility = Visibility.Collapsed;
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
        AddTranscriptBlock(label);
        AddTranscriptBlock(body);
        ScrollToEnd();
    }

    private void RenderAssistantMessage(string text)
    {
        var label = new Paragraph(new Run(L("Dialog.AI.Assistant", "Assistant")))
        {
            Margin = new Thickness(0, 8, 0, 2),
            FontWeight = FontWeights.SemiBold,
            Foreground = AccentBrush,
        };
        var body = new Paragraph(new Run(text)) { Margin = new Thickness(0, 2, 0, 8) };
        AddTranscriptBlock(label);
        AddTranscriptBlock(body);
        AiMarkdownRenderer.Replace(TranscriptDocument, body, text);
    }

    private Paragraph AddStreamingParagraph()
    {
        EmptyHint.Visibility = Visibility.Collapsed;
        var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 8) };
        AddTranscriptBlock(paragraph);
        return paragraph;
    }

    /// <summary>流式 delta 合并：40ms 内的多个 token 只改一次 FlowDocument 并滚一次。
    /// 逐 token Inlines.Add + ScrollToEnd 会让长回答持续整段重排，UI 打字机效果卡顿。</summary>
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
            AddTranscriptBlock(paragraph);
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

    /// <summary>
    /// 所有段落统一从这里追加：超过 MaxTranscriptBlocks 就淘汰最旧的，
    /// 但在途的回答/思考段落永不淘汰，避免流式过程中把正在写的段落删掉。
    /// </summary>
    private void AddTranscriptBlock(Block block)
    {
        TranscriptDocument.Blocks.Add(block);
        var blocks = TranscriptDocument.Blocks;
        while (blocks.Count > MaxTranscriptBlocks)
        {
            var oldest = blocks.First();
            if (ReferenceEquals(oldest, _assistantParagraph)
                || ReferenceEquals(oldest, _reasoningParagraph))
            {
                break;
            }

            blocks.Remove(oldest);
        }
    }

    private void AddTimelineLine(string text, Brush brush)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 2, 0, 2),
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11,
            Foreground = brush,
        };
        AddTranscriptBlock(paragraph);
        ScrollToEnd();
    }

    private void AddErrorLine(string text)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            Margin = new Thickness(0, 4, 0, 4),
            Foreground = ErrorBrush,
        };
        AddTranscriptBlock(paragraph);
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
        // 每个标签各有一份结果面板：只展示属于当前文档的提案，切回旧标签不会看到别人的修改。
        if (_documentId is { Length: > 0 } documentId &&
            proposal.DocumentId.Length > 0 &&
            !string.Equals(documentId, proposal.DocumentId, StringComparison.Ordinal))
        {
            return;
        }

        _proposal = proposal;
        ProposalTitle.Text = string.Format(
            CultureInfo.CurrentCulture,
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

        var result = await _edits.AcceptAsync(_proposal, CancellationToken.None).ConfigureAwait(true);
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

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        StatusRow.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateButtons()
    {
        var available = _assistant is not null;
        SendButton.IsEnabled = available && !_busy && !string.IsNullOrWhiteSpace(InputBox.Text);
        CancelButton.IsEnabled = _busy;
        AcceptButton.IsEnabled = !_busy && _proposal is not null;
        RejectButton.IsEnabled = !_busy && _proposal is not null;
        RetryButton.IsEnabled = !_busy && _lastUserMessage is not null;
        InputBox.IsEnabled = available && !_busy;
        NewChatButton.IsEnabled = available && !_busy;
        SettingsButton.IsEnabled = _settings is not null;
    }

    private void ScrollToEnd() => TranscriptView.ScrollToEnd();

    private static string Truncate(string text, int limit) =>
        text.Length <= limit ? text : text[..limit] + "…";

    private static string L(string key, string fallback) =>
        LocalizationHub.Current?[key] ?? fallback;

    private Brush AccentBrush => FindBrush("AccentBrush", Brushes.SteelBlue);

    private Brush MutedBrush => FindBrush("MutedForegroundBrush", Brushes.Gray);

    private Brush ErrorBrush => FindBrush("ErrorBrush", Brushes.IndianRed);

    private Brush SubtleBrush => FindBrush("AccentSubtleBrush", Brushes.Transparent);

    private Brush FindBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;
}