using System.Windows;

namespace LinqCode.UI.Results;

// 挂载生命周期：Attach/Detach 把助手、设置、上下文、会话控制器一次性接上或断开，
// 开关是 _attached；ApplyAvailability 决定「有没有 AI 可用」，RefreshKeyStatusAsync 刷密钥状态。
public partial class AiChatPanel
{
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
}