using System.Windows;
using LinqCode.Abstractions.Plugins;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class PluginPermissionDialog : Window
{
    public PluginPermissionDialog(PluginPermissionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);

        var localizer = LocalizationHub.Current;
        IntroText.Text = localizer?.Format(
                "Dialog.Plugins.PermissionIntro",
                request.PluginName,
                request.PluginId)
            ?? $"{request.PluginName} ({request.PluginId}) requests:";
        PermissionList.ItemsSource = DescribePermissions(request.Permissions);
        Decision = PluginPermissionDecision.Denied;
    }

    public PluginPermissionDecision Decision { get; private set; }

    private IReadOnlyList<string> DescribePermissions(PluginPermissions permissions)
    {
        var localizer = LocalizationHub.Current;
        var result = new List<string>();
        foreach (var permission in Enum.GetValues<PluginPermissions>())
        {
            if (permission == PluginPermissions.None || !permissions.HasFlag(permission))
            {
                continue;
            }

            var key = "Dialog.Plugins.Permission." + permission;
            result.Add("• " + (localizer?[key] ?? permission.ToString()));
        }

        return result;
    }

    private void OnAllowClick(object sender, RoutedEventArgs e)
    {
        Decision = PluginPermissionDecision.Allowed;
        DialogResult = true;
    }

    private void OnAllowForSessionClick(object sender, RoutedEventArgs e)
    {
        Decision = PluginPermissionDecision.AllowedForSession;
        DialogResult = true;
    }

    private void OnDenyClick(object sender, RoutedEventArgs e)
    {
        Decision = PluginPermissionDecision.Denied;
        DialogResult = false;
    }
}
