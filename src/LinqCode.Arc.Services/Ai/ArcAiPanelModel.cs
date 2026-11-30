using System.Collections.ObjectModel;
using LinqCode.Abstractions.Ai;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Ai;

/// <summary>输出面板「AI」页的视图模型：会话、流式回复、取消与内联修改确认。</summary>
public sealed partial class ArcAiPanelModel : ObservableObject, IDisposable
{
    private readonly ArcDocument _document;
    private readonly IAiAssistant _assistant;
    private readonly IAiSettingsService _settings;
    private readonly IAiEditApplier? _editApplier;
    private readonly Action<Action> _post;
    private readonly List<AiChatMessage> _history = [];
    private readonly ObservableCollection<ArcAiMessage> _messages = [];

    private CancellationTokenSource? _cancellation;
    private string _input = string.Empty;
    private string _statusText = Loc("Ai.Hint", "向 AI 提问，或让它解释结果、修错、生成 SQL。");
    private bool _isBusy;
    private bool _isConfigured;
    private ArcAiProposal? _pendingProposal;

    public ArcAiPanelModel(
        ArcDocument document,
        IAiAssistant assistant,
        IAiSettingsService settings,
        IAiEditApplier? editApplier = null,
        Action<Action>? post = null)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _assistant = assistant ?? throw new ArgumentNullException(nameof(assistant));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _editApplier = editApplier;
        _post = post ?? (action => action());

        SendCommand = new RelayCommand(SendAsync, () => !IsBusy && !string.IsNullOrWhiteSpace(Input));
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
        ClearCommand = new RelayCommand(Clear, () => Messages.Count > 0 && !IsBusy);
        ConfigureCommand = new RelayCommand(
            () => ConfigureAsync is null ? Task.CompletedTask : ConfigureAsync(),
            () => !IsBusy);
        AcceptProposalCommand = new RelayCommand(AcceptProposalAsync, () => PendingProposal is not null);
        RejectProposalCommand = new RelayCommand(RejectProposal, () => PendingProposal is not null);

        if (_editApplier is not null)
        {
            _editApplier.ProposalReady += OnProposalReady;
        }

        _settings.Changed += OnSettingsChanged;
        _ = RefreshConfiguredAsync();
    }

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    public ObservableCollection<ArcAiMessage> Messages => _messages;

    public void Clear()
    {
        if (IsBusy)
        {
            return;
        }

        _messages.Clear();
        _history.Clear();
        PendingProposal = null;
        StatusText = Loc("Ai.Cleared", "已清空对话。");
        RaisePropertyChanged(nameof(HasMessages));
        ClearCommand.RaiseCanExecuteChanged();
    }

    private ArcAiMessage AddMessage(string role, string text, bool streaming = false)
    {
        var message = new ArcAiMessage(role, text, streaming);
        _messages.Add(message);
        RaisePropertyChanged(nameof(HasMessages));
        ClearCommand.RaiseCanExecuteChanged();
        return message;
    }

    private void TrimHistory()
    {
        const int maxMessages = 40;
        if (_history.Count > maxMessages)
        {
            _history.RemoveRange(0, _history.Count - maxMessages);
        }
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        if (_editApplier is not null)
        {
            _editApplier.ProposalReady -= OnProposalReady;
        }

        _cancellation?.Cancel();
        _cancellation?.Dispose();
        _cancellation = null;
        GC.SuppressFinalize(this);
    }
}
