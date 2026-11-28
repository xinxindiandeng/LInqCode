using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Connections;
using LinqCode.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>新增/编辑连接；密码只在这一刻进入密钥库，界面不回显已保存的密码。</summary>
public partial class ConnectionDialog : Window
{
    private readonly ArcConnectionService? _service;
    private readonly ArcConnection? _existing;

    /// <summary>设计器/运行时加载器用；真实使用走带服务的构造。</summary>
    public ConnectionDialog()
    {
        InitializeComponent();
    }

    public ConnectionDialog(ArcConnectionService service, ArcConnection? existing = null)
        : this()
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        _existing = existing;
        Title = Loc?[existing is null ? "Dialog.Connection.NewTitle" : "Dialog.Connection.EditTitle"]
            ?? Title;

        DriverBox.ItemsSource = service.Drivers;
        DriverBox.SelectedItem = FindDriver(service.Drivers, existing?.DriverId)
            ?? (service.Drivers.Count > 0 ? service.Drivers[0] : null);

        if (existing is not null)
        {
            NameBox.Text = existing.Name;
            ConnectionBox.Text = existing.ConnectionString;
            if (existing.HasPasswordReference)
            {
                PasswordBox.PlaceholderText =
                    Loc?["Dialog.Connection.PasswordPlaceholderExisting"]
                        ?? "已保存密码引用；留空保持不变";
            }
        }
    }

    private static ArcConnectionDriver? FindDriver(
        IReadOnlyList<ArcConnectionDriver> drivers,
        string? driverId)
    {
        foreach (var driver in drivers)
        {
            if (string.Equals(driver.Id, driverId, StringComparison.OrdinalIgnoreCase))
            {
                return driver;
            }
        }

        return null;
    }

    /// <summary>保存后的连接定义；取消时为空。</summary>
    public ConnectionInfo? Saved { get; private set; }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;

    private async void OnTestClick(object? sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            ShowStatus(Loc?["Dialog.Connection.ServiceMissing"] ?? "连接服务未初始化。", isError: true);
            return;
        }

        if (!TryBuild(out var info, out var error))
        {
            ShowStatus(error!, isError: true);
            return;
        }

        ShowStatus(Loc?["Dialog.Connection.Testing"] ?? "Testing...", isError: false);
        var result = await _service.TestAsync(info, ReadPassword()).ConfigureAwait(true);
        ShowStatus(
            result.Success
                ? Loc?["Dialog.Connection.TestSucceeded"] ?? "Connected."
                : result.Message,
            isError: !result.Success);
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            ShowStatus(Loc?["Dialog.Connection.ServiceMissing"] ?? "连接服务未初始化。", isError: true);
            return;
        }

        if (!TryBuild(out var info, out var error))
        {
            ShowStatus(error!, isError: true);
            return;
        }

        try
        {
            var saved = await _service.SaveAsync(info, ReadPassword()).ConfigureAwait(true);
            Saved = saved.Info;
            Close(true);
        }
        catch (SecretStoreUnavailableException)
        {
            ShowStatus(
                Loc?["Dialog.Connection.SecretStoreUnavailable"]
                    ?? "No secure secret store is available; remove the password and save again.",
                isError: true);
        }
        catch (Exception exception) when (
            exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            ShowStatus(
                Loc?.Format("Dialog.Connection.SaveFailed", exception.Message) ?? exception.Message,
                isError: true);
        }
    }

    private bool TryBuild(out ConnectionInfo info, out string? error)
    {
        info = new ConnectionInfo
        {
            Id = _existing?.Id ?? Guid.NewGuid(),
            Name = NameBox.Text?.Trim() ?? string.Empty,
            DriverId = (DriverBox.SelectedItem as ArcConnectionDriver)?.Id ?? string.Empty,
            ConnectionString = ConnectionBox.Text?.Trim(),
            PasswordRef = _existing?.Info.PasswordRef,
        };

        if (string.IsNullOrWhiteSpace(info.Name))
        {
            error = Loc?["Dialog.Connection.NameRequired"] ?? "Name is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(info.DriverId))
        {
            error = Loc?["Dialog.Connection.DriverRequired"] ?? "Select a driver.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(info.ConnectionString))
        {
            error = Loc?["Dialog.Connection.ConnectionStringRequired"] ?? "Connection string is required.";
            return false;
        }

        error = null;
        return true;
    }

    private string? ReadPassword() =>
        string.IsNullOrEmpty(PasswordBox.Text) ? null : PasswordBox.Text;

    private void ShowStatus(string message, bool isError)
    {
        StatusText.Text = message;
        // 常态交给主题前景色；失败才换成主题里的 ErrorBrush。
        StatusText.Foreground = isError ? ErrorBrush : null;
        StatusText.IsVisible = true;
    }

    private Avalonia.Media.IBrush ErrorBrush => Avalonia.Application.Current is { } app
        && app.TryFindResource("ErrorBrush", ActualThemeVariant, out var value)
        && value is Avalonia.Media.IBrush brush
            ? brush
            : Avalonia.Media.Brushes.IndianRed;
}
