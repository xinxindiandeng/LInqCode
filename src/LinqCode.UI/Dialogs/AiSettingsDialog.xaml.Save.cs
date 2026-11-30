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
    // 落盘与 key 状态：保存成功才刷新 key 提示，失败保留编辑内容。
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
}