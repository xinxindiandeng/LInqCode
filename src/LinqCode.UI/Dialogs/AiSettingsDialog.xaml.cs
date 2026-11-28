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

    private void LoadSnapshot(AiSettingsSnapshot snapshot, string? selectId)
    {
        _loading = true;
        try
        {
            var batch = new List<ProfileRow>();
            foreach (var profile in snapshot.Profiles)
            {
                batch.Add(new ProfileRow(profile));
            }

            _rows.ReplaceAll(batch);

            ActiveCombo.SelectedItem = _rows.FirstOrDefault(row =>
                string.Equals(row.Id, snapshot.ActiveProfileId, StringComparison.OrdinalIgnoreCase)) ??
                _rows.FirstOrDefault();
            _current = _rows.FirstOrDefault(row =>
                string.Equals(row.Id, selectId, StringComparison.OrdinalIgnoreCase)) ??
                _rows.FirstOrDefault();
            ProfileList.SelectedItem = _current;
        }
        finally
        {
            _loading = false;
        }

        LoadForm(_current);
    }

    private void LoadForm(ProfileRow? row)
    {
        if (row is null)
        {
            return;
        }

        _loading = true;
        try
        {
            NameBox.Text = row.Name;
            EndpointBox.Text = row.Endpoint;
            ModelBox.Text = row.Model;
            KeyReferenceBox.Text = row.KeyReference;
            TemperatureBox.Text = row.Temperature?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
            MaxTokensBox.Text = row.MaxOutputTokens.ToString(CultureInfo.CurrentCulture);
            TimeoutBox.Text = row.RequestTimeoutSeconds.ToString(CultureInfo.CurrentCulture);
            EnabledBox.IsChecked = row.Enabled;
            ApiKeyBox.Clear();
        }
        finally
        {
            _loading = false;
        }
    }

    private void CommitForm()
    {
        if (_loading || _current is null)
        {
            return;
        }

        _current.Name = NameBox.Text.Trim();
        _current.Endpoint = EndpointBox.Text.Trim();
        _current.Model = ModelBox.Text.Trim();
        _current.KeyReference = KeyReferenceBox.Text.Trim();
        _current.Temperature = ParseFloat(TemperatureBox.Text);
        _current.MaxOutputTokens = ParseInt(MaxTokensBox.Text, 2048);
        _current.RequestTimeoutSeconds = ParseInt(TimeoutBox.Text, 120);
        _current.Enabled = EnabledBox.IsChecked == true;
        ProfileList.Items.Refresh();
    }

    private async void OnProfileSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        CommitForm();
        _current = ProfileList.SelectedItem as ProfileRow;
        LoadForm(_current);
        await RefreshKeyStatusAsync().ConfigureAwait(true);
    }

    private void OnActiveSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_loading && ActiveCombo.SelectedItem is ProfileRow row)
        {
            _current = _current ?? row;
        }
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        CommitForm();
        var index = 1;
        while (_rows.Any(row => string.Equals(
                   row.Id,
                   "profile-" + index.ToString(CultureInfo.InvariantCulture),
                   StringComparison.OrdinalIgnoreCase)))
        {
            index++;
        }

        var source = _current;
        var row = new ProfileRow(new AiProfile(
            "profile-" + index.ToString(CultureInfo.InvariantCulture),
            L("Dialog.AI.NewProfile", "New profile") + " " + index,
            source?.Endpoint ?? "https://api.openai.com/v1",
            source?.Model ?? "gpt-4o-mini",
            "ai.profile-" + index.ToString(CultureInfo.InvariantCulture),
            0.2f,
            source?.MaxOutputTokens ?? 2048,
            source?.RequestTimeoutSeconds ?? 120));
        _rows.Add(row);
        _current = row;
        ProfileList.SelectedItem = row;
        ActiveCombo.Items.Refresh();
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        CommitForm();
        if (_current is null)
        {
            return;
        }

        if (_rows.Count <= 1)
        {
            SetStatus(L("Dialog.AI.AtLeastOneProfile", "At least one profile is required."), error: true);
            return;
        }

        var removed = _current;
        var index = _rows.IndexOf(removed);
        _rows.Remove(removed);
        if (ReferenceEquals(ActiveCombo.SelectedItem, removed))
        {
            ActiveCombo.SelectedItem = _rows[0];
        }

        ProfileList.SelectedIndex = Math.Min(index, _rows.Count - 1);
        _current = ProfileList.SelectedItem as ProfileRow;
        LoadForm(_current);
    }

    private async void OnSetKeyClick(object sender, RoutedEventArgs e)
    {
        if (_current is null)
        {
            return;
        }

        var key = ApiKeyBox.Password;
        if (string.IsNullOrWhiteSpace(key))
        {
            SetStatus(L("Dialog.AI.KeyMissing", "No API key is stored for this profile."), error: true);
            return;
        }

        if (!await SaveCoreAsync(showStatus: false).ConfigureAwait(true))
        {
            return;
        }

        try
        {
            await _settings.SetApiKeyAsync(_current.Id, key, CancellationToken.None);
            ApiKeyBox.Clear();
            SetStatus(L("Dialog.AI.KeySaved", "API key saved."), error: false);
            await RefreshKeyStatusAsync().ConfigureAwait(true);
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        if (_current is null)
        {
            return;
        }

        if (!await SaveCoreAsync(showStatus: false).ConfigureAwait(true))
        {
            return;
        }

        SetStatus(L("Dialog.AI.Testing", "Testing connection…"), error: false);
        try
        {
            var result = await _settings.TestAsync(_current.Id, CancellationToken.None);
            SetStatus(result.Message, !result.Success);
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e) =>
        await SaveCoreAsync(showStatus: true).ConfigureAwait(true);

    private async Task<bool> SaveCoreAsync(bool showStatus)
    {
        CommitForm();
        if (_rows.Count == 0)
        {
            SetStatus(L("Dialog.AI.AtLeastOneProfile", "At least one profile is required."), error: true);
            return false;
        }

        var active = (ActiveCombo.SelectedItem as ProfileRow)?.Id ?? _rows[0].Id;
        var snapshot = new AiSettingsSnapshot(active, _rows.Select(row => row.ToProfile()).ToList());
        try
        {
            await _settings.SaveAsync(snapshot, CancellationToken.None);
            if (showStatus)
            {
                SetStatus(L("Dialog.AI.Saved", "Settings saved."), error: false);
            }

            LoadSnapshot(_settings.Current, _current?.Id);
            await RefreshKeyStatusAsync().ConfigureAwait(true);
            return true;
        }
        catch (Exception exception)
        {
            SetStatus(exception.Message, error: true);
            return false;
        }
    }

    private async Task RefreshKeyStatusAsync()
    {
        if (_current is null)
        {
            return;
        }

        try
        {
            var hasKey = await _settings.HasApiKeyAsync(_current.Id, CancellationToken.None);
            KeyStatusText.Text = hasKey
                ? L("Dialog.AI.KeyPresent", "An API key is stored.")
                : L("Dialog.AI.KeyMissing", "No API key is stored for this profile.");
            KeyStatusText.Foreground = hasKey
                ? FindBrush("MutedForegroundBrush", Brushes.Gray)
                : FindBrush("WarningBrush", Brushes.Orange);
        }
        catch (Exception)
        {
            KeyStatusText.Text = string.Empty;
        }
    }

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

    private sealed class ProfileRow
    {
        public ProfileRow(AiProfile profile)
        {
            Id = profile.Id;
            Name = profile.Name;
            Endpoint = profile.Endpoint;
            Model = profile.Model;
            KeyReference = profile.KeyReference;
            Temperature = profile.Temperature;
            MaxOutputTokens = profile.MaxOutputTokens;
            RequestTimeoutSeconds = profile.RequestTimeoutSeconds;
            Enabled = profile.Enabled;
        }

        public string Id { get; }

        public string Name { get; set; }

        public string Endpoint { get; set; }

        public string Model { get; set; }

        public string KeyReference { get; set; }

        public float? Temperature { get; set; }

        public int MaxOutputTokens { get; set; }

        public int RequestTimeoutSeconds { get; set; }

        public bool Enabled { get; set; }

        public AiProfile ToProfile() => new(
            Id,
            Name,
            Endpoint,
            Model,
            KeyReference,
            Temperature,
            MaxOutputTokens,
            RequestTimeoutSeconds,
            Enabled);
    }
}