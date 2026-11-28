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
