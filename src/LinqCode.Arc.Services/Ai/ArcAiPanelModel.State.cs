using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Ai;

// 面板的可观察状态与命令：IsBusy/StatusText/Input 等属性与六个 RelayCommand。
// 状态置位与命令可用性是一对（CanExecute 依赖 IsBusy），改动要看同一屏。
public sealed partial class ArcAiPanelModel : ObservableObject, IDisposable
{
    public RelayCommand SendCommand { get; }

    public RelayCommand CancelCommand { get; }

    public RelayCommand ClearCommand { get; }

    public RelayCommand ConfigureCommand { get; }

    public RelayCommand AcceptProposalCommand { get; }

    public RelayCommand RejectProposalCommand { get; }

    /// <summary>由壳层接的设置对话框；为空时按钮只提示尚未接入。</summary>
    public Func<Task>? ConfigureAsync { get; set; }

    public string Input
    {
        get => _input;
        set
        {
            if (SetProperty(ref _input, value))
            {
                SendCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
            {
                return;
            }

            SendCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
            ClearCommand.RaiseCanExecuteChanged();
            ConfigureCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsConfigured
    {
        get => _isConfigured;
        private set
        {
            if (SetProperty(ref _isConfigured, value))
            {
                RaisePropertyChanged(nameof(ConfigurationText));
            }
        }
    }

    public string ConfigurationText
    {
        get
        {
            var profile = _settings.Current.ActiveProfile;
            if (profile is null)
            {
                return Loc("Ai.NotConfigured", "尚未配置 AI。");
            }

            return IsConfigured
                ? $"{profile.Model} @ {profile.Endpoint}"
                : ArcLocalizationHub.Current?.Format("Ai.KeyMissing", profile.Model, profile.Endpoint)
                    ?? $"缺少密钥：{profile.Model} @ {profile.Endpoint}";
        }
    }

    public ArcAiProposal? PendingProposal
    {
        get => _pendingProposal;
        private set
        {
            if (!SetProperty(ref _pendingProposal, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(HasPendingProposal));
            AcceptProposalCommand.RaiseCanExecuteChanged();
            RejectProposalCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasPendingProposal => _pendingProposal is not null;

    public bool HasMessages => _messages.Count > 0;

    public async Task RefreshConfiguredAsync()
    {
        var profile = _settings.Current.ActiveProfile;
        IsConfigured = profile is not null &&
            await _settings.HasApiKeyAsync(profile.Id, CancellationToken.None).ConfigureAwait(true);
        RaisePropertyChanged(nameof(ConfigurationText));
    }

    public void RequestFocusInput() => RaisePropertyChanged(nameof(Input));

    private void OnSettingsChanged(object? sender, EventArgs e) => _ = RefreshConfiguredAsync();
}
