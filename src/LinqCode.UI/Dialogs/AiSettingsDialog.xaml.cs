using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>多配置 AI 设置；API Key 只写入 ISecretStore，界面不回读明文。</summary>
public partial class AiSettingsDialog : Window
{
    private readonly IAiSettingsService _settings;
    private readonly BulkObservableCollection<ProfileRow> _rows = [];
    private ProfileRow? _current;
    private bool _loading;

    public AiSettingsDialog(IAiSettingsService settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _settings = settings;
        ProfileList.ItemsSource = _rows;
        ActiveCombo.ItemsSource = _rows;
        LoadSnapshot(settings.Current, selectId: null);
        Loaded += async (_, _) => await RefreshKeyStatusAsync().ConfigureAwait(true);
    }

    private static string L(string key, string fallback) =>
        LocalizationHub.Current?[key] ?? fallback;

    private void SetStatus(string text, bool error)
    {
        StatusText.Text = text;
        StatusText.Foreground = error
            ? FindBrush("ErrorBrush", Brushes.IndianRed)
            : FindBrush("MutedForegroundBrush", Brushes.Gray);
    }

    private Brush FindBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private static float? ParseFloat(string text) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            ? value
            : null;

    private static int ParseInt(string text, int fallback) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var value)
            ? value
            : fallback;
}