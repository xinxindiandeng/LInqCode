using System.Globalization;
using System.Text;
using System.Windows.Controls;
using System.Windows.Documents;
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