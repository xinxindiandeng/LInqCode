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
    // 表单：快照 → 列表、列表行 → 表单、表单 → 行。三向搬运由 _loading 防重入。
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
}