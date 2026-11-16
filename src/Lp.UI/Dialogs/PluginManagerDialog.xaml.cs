using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Lp.Abstractions.Plugins;
using Lp.UI.Localization;
using Lp.UI.Themes;

namespace Lp.UI.Dialogs;

public partial class PluginManagerDialog : Window
{
    private sealed record PluginRow(
        PluginDescriptor Descriptor,
        string Name,
        string Id,
        string Version,
        string StateText,
        string ErrorText);

    private readonly IPluginManager _manager;
    private readonly ObservableCollection<PluginRow> _rows = [];

    public PluginManagerDialog(IPluginManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _manager = manager;
        PluginList.ItemsSource = _rows;
        RefreshRows();
    }

    private void RefreshRows(string? selectId = null)
    {
        var localizer = LocalizationHub.Current;
        _rows.Clear();
        foreach (var descriptor in _manager.Plugins.OrderBy(plugin => plugin.Id, StringComparer.OrdinalIgnoreCase))
        {
            var stateText = localizer?["Dialog.Plugins.State." + descriptor.State]
                ?? descriptor.State.ToString();
            var errorText = string.IsNullOrEmpty(descriptor.ErrorCode)
                ? descriptor.ErrorMessage ?? string.Empty
                : $"{descriptor.ErrorCode}: {descriptor.ErrorMessage}";

            _rows.Add(new PluginRow(descriptor, descriptor.Name, descriptor.Id, descriptor.Version, stateText, errorText));
            if (string.Equals(descriptor.Id, selectId, StringComparison.Ordinal))
            {
                PluginList.SelectedItem = _rows[^1];
            }
        }

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var descriptor = SelectedDescriptor;
        EnableButton.IsEnabled = descriptor?.CanEnable == true;
        DisableButton.IsEnabled = descriptor?.CanDisable == true;
        UnloadButton.IsEnabled = descriptor?.CanUnload == true;
    }

    private PluginDescriptor? SelectedDescriptor =>
        PluginList.SelectedItem is PluginRow row ? row.Descriptor : null;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshRows();

    private async void OnEnableClick(object sender, RoutedEventArgs e)
    {
        if (SelectedDescriptor is not { } descriptor)
        {
            return;
        }

        await RunAsync(descriptor.Id, () => _manager.EnableAsync(descriptor.Id, CancellationToken.None));
    }

    private async void OnDisableClick(object sender, RoutedEventArgs e)
    {
        if (SelectedDescriptor is not { } descriptor)
        {
            return;
        }

        await RunAsync(descriptor.Id, () => _manager.DisableAsync(descriptor.Id, CancellationToken.None));
    }

    private async void OnUnloadClick(object sender, RoutedEventArgs e)
    {
        if (SelectedDescriptor is not { } descriptor)
        {
            return;
        }

        await RunAsync(descriptor.Id, () => _manager.UnloadAsync(descriptor.Id, CancellationToken.None));
    }

    private async Task RunAsync(string pluginId, Func<Task> operation)
    {
        ShowError(null);
        EnableButton.IsEnabled = false;
        DisableButton.IsEnabled = false;
        UnloadButton.IsEnabled = false;
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            RefreshRows(pluginId);
        }
    }

    private void ShowError(string? message)
    {
        ErrorText.Text = message ?? string.Empty;
        ErrorText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
