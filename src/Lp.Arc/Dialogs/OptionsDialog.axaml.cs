using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Lp.Arc.Localization;
using Lp.Arc.Services.Settings;

namespace Lp.Arc.Dialogs;

/// <summary>
/// 选项对话框：字段与 WPF 版 <c>OptionsDialog</c> 一致，主题不在这里改（沿用工具栏/菜单里的切换）。
/// </summary>
public partial class OptionsDialog : Window
{
    private readonly ArcPreferences _current;

    public OptionsDialog()
        : this(new ArcPreferences())
    {
    }

    public OptionsDialog(ArcPreferences current)
    {
        ArgumentNullException.ThrowIfNull(current);
        InitializeComponent();
        _current = current;

        var system = ArcLocalizationHub.Current?["Dialog.Options.Language.System"] ?? "System default";
        LanguageBox.ItemsSource = new[]
        {
            new ComboBoxItem { Content = system, Tag = string.Empty },
            new ComboBoxItem { Content = "中文（简体）", Tag = "zh-Hans" },
            new ComboBoxItem { Content = "English", Tag = "en" },
        };
        LanguageBox.SelectedItem = LanguageBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals((string?)item.Tag, current.Culture, StringComparison.OrdinalIgnoreCase))
            ?? LanguageBox.Items.OfType<ComboBoxItem>().FirstOrDefault();

        ProcessIsolationBox.IsChecked = current.ProcessIsolation;
        ShowResultsPanelBox.IsChecked = current.ShowResultsPanel;
        SoftCancelBox.Text = current.SoftCancelMs.ToString(CultureInfo.InvariantCulture);
        HardCancelBox.Text = current.HardCancelMs.ToString(CultureInfo.InvariantCulture);

        Preferences = current;
    }

    /// <summary>保存后的完整设置快照；取消时保持原值。</summary>
    public ArcPreferences Preferences { get; private set; }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (!TryParsePositive(SoftCancelBox.Text, out var soft)
            || !TryParsePositive(HardCancelBox.Text, out var hard)
            || hard < soft)
        {
            ErrorText.Text = ArcLocalizationHub.Current?["Dialog.Options.InvalidTimeout"]
                ?? "Timeouts must be positive numbers.";
            ErrorText.IsVisible = true;
            return;
        }

        Preferences = _current with
        {
            Culture = (LanguageBox.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty,
            ProcessIsolation = ProcessIsolationBox.IsChecked == true,
            ShowResultsPanel = ShowResultsPanelBox.IsChecked == true,
            SoftCancelMs = soft,
            HardCancelMs = hard,
        };
        Close(true);
    }

    private static bool TryParsePositive(string? text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out value) && value > 0;
}
