using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class AiSettingsDialog : Window
{
    // 事件：切 profile、设默认、增删、设 key、测试、保存。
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
}