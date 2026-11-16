using System.Globalization;
using System.Windows;
using Lp.UI.Localization;
using Lp.UI.Themes;

namespace Lp.UI.Dialogs;

public partial class OptionsDialog : Window
{
    private sealed record LanguageOption(string Value, string Display);

    private readonly string _theme;

    public OptionsDialog(UiPreferences current)
    {
        ArgumentNullException.ThrowIfNull(current);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _theme = current.Theme;

        var localizer = LocalizationHub.Current;
        var system = localizer?["Dialog.Options.Language.System"] ?? "System default";
        LanguageBox.ItemsSource = new[]
        {
            new LanguageOption(string.Empty, system),
            new LanguageOption("zh-Hans", "中文（简体）"),
            new LanguageOption("en", "English"),
        };
        LanguageBox.SelectedValue = current.Culture ?? string.Empty;
        if (LanguageBox.SelectedIndex < 0)
        {
            LanguageBox.SelectedIndex = 0;
        }

        ProcessIsolationBox.IsChecked = current.ProcessIsolation;
        ShowResultsPanelBox.IsChecked = current.ShowResultsPanel;
        SoftCancelBox.Text = current.SoftCancelMs.ToString(CultureInfo.InvariantCulture);
        HardCancelBox.Text = current.HardCancelMs.ToString(CultureInfo.InvariantCulture);
        Preferences = current;
    }

    public UiPreferences Preferences { get; private set; }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!TryParsePositive(SoftCancelBox.Text, out var soft)
            || !TryParsePositive(HardCancelBox.Text, out var hard)
            || hard < soft)
        {
            ErrorText.Text = LocalizationHub.Current?["Dialog.Options.InvalidTimeout"]
                ?? "Timeouts must be positive numbers.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        Preferences = new UiPreferences(
            LanguageBox.SelectedValue as string ?? string.Empty,
            ProcessIsolationBox.IsChecked == true,
            soft,
            hard,
            _theme,
            ShowResultsPanelBox.IsChecked == true);
        DialogResult = true;
    }

    private static bool TryParsePositive(string text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out value) && value > 0;
}
