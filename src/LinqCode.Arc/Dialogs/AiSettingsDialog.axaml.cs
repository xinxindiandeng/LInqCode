using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Ai;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>AI 端点/模型与本次会话密钥；密钥只经 ISecretStore，界面不回读明文。</summary>
public partial class AiSettingsDialog : Window
{
    private readonly ArcAiAssistantService? _service;

    public AiSettingsDialog()
    {
        InitializeComponent();
    }

    public AiSettingsDialog(ArcAiAssistantService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        InitializeComponent();

        var profile = service.ActiveProfile;
        if (profile is not null)
        {
            EndpointBox.Text = profile.Endpoint;
            ModelBox.Text = profile.Model;
        }

        Loaded += async (_, _) => await RefreshKeyStatusAsync().ConfigureAwait(true);
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e) =>
        await SaveAsync(showStatus: true).ConfigureAwait(true);

    private async void OnTestClick(object? sender, RoutedEventArgs e)
    {
        if (!await SaveAsync(showStatus: false).ConfigureAwait(true))
        {
            return;
        }

        SetStatus(Loc?["Dialog.AI.Testing"] ?? "正在测试连接…");
        try
        {
            var result = await _service!.TestAsync(CancellationToken.None).ConfigureAwait(true);
            SetStatus(result.Success
                ? Loc?.Format("Dialog.AI.TestSucceeded", result.Message)
                    ?? $"连接成功：{result.Message}"
                : Loc?.Format("Dialog.AI.TestFailed", result.Message)
                    ?? $"连接失败：{result.Message}");
        }
        catch (Exception exception)
        {
            SetStatus(Loc?.Format("Dialog.AI.TestError", exception.Message)
                ?? $"测试失败：{exception.Message}");
        }
    }

    private async Task<bool> SaveAsync(bool showStatus)
    {
        if (_service is null)
        {
            SetStatus(Loc?["Dialog.AI.NoService"] ?? "AI 服务尚未装配。");
            return false;
        }

        var endpoint = EndpointBox.Text?.Trim() ?? string.Empty;
        var model = ModelBox.Text?.Trim() ?? string.Empty;
        if (endpoint.Length == 0 || model.Length == 0)
        {
            SetStatus(Loc?["Dialog.AI.EndpointRequired"] ?? "端点和模型都不能为空。");
            return false;
        }

        try
        {
            await _service.SaveProfileAsync(endpoint, model, CancellationToken.None)
                .ConfigureAwait(true);

            var key = ApiKeyBox.Text;
            if (!string.IsNullOrWhiteSpace(key))
            {
                await _service.SetApiKeyAsync(key, CancellationToken.None).ConfigureAwait(true);
                ApiKeyBox.Clear();
            }

            await RefreshKeyStatusAsync().ConfigureAwait(true);
            if (showStatus)
            {
                SetStatus(Loc?["Dialog.AI.SavedForSession"] ?? "已保存。密钥只保留在本次会话内。");
            }

            return true;
        }
        catch (Exception exception)
        {
            SetStatus((Loc?["Dialog.AI.SaveFailed"] ?? "保存失败：") + exception.Message);
            return false;
        }
    }

    private async Task RefreshKeyStatusAsync()
    {
        if (_service is null)
        {
            return;
        }

        try
        {
            if (_service.ActiveProfile is not { } profile)
            {
                KeyStatusText.Text = Loc?["Dialog.AI.NotConfigured"] ?? "尚未配置";
                return;
            }

            var hasKey = await _service.Settings
                .HasApiKeyAsync(profile.Id, CancellationToken.None)
                .ConfigureAwait(true);
            KeyStatusText.Text = hasKey
                ? Loc?["Dialog.AI.KeySessionPresent"] ?? "本次会话已提供密钥"
                : Loc?["Dialog.AI.KeySessionMissing"] ?? "尚未提供密钥";
        }
        catch (Exception)
        {
            KeyStatusText.Text = string.Empty;
        }
    }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    private void SetStatus(string text) => StatusText.Text = text;
}
