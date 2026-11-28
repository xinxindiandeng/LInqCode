using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.NuGet;
using LinqCode.Core.Queries;
using LinqCode.UI.Localization;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class NuGetManagerDialog : Window
{
    private sealed record PackageRow(string Id, string Version, string Description);

    private static readonly Brush InfoBrush = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2));
    private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xF1, 0x4C, 0x4C));

    private readonly IPackageRestorer _restorer;
    private readonly QueryTabViewModel? _tab;
    private readonly BulkObservableCollection<PackageRow> _rows = [];
    private bool _busy;

    public NuGetManagerDialog(IPackageRestorer restorer, QueryTabViewModel? tab)
    {
        ArgumentNullException.ThrowIfNull(restorer);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _restorer = restorer;
        _tab = tab;
        PackageList.ItemsSource = _rows;
        SearchBox.Focus();
        RefreshInstalled();
        if (_tab is null)
        {
            ShowStatus(L("Dialog.NuGet.NoQuery"));
        }

        // 打开即从 NuGet 官网拉一份热门包列表，避免界面一片空白。
        _ = SearchAsync();
    }

    private PackageRow? SelectedPackage => PackageList.SelectedItem as PackageRow;

    private string? SelectedVersion => VersionBox.SelectedItem as string;

    private async void OnSearchClick(object sender, RoutedEventArgs e) => await SearchAsync();

    private void OnSearchBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = SearchAsync();
        }
    }

    private void OnClearSearchClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        SearchBox.Focus();
    }

    private async Task SearchAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        VersionBox.ItemsSource = null;
        UpdateButtons();
        ShowStatus(L("Dialog.NuGet.Searching"));
        try
        {
            var results = await _restorer.SearchAsync(SearchBox.Text, CancellationToken.None);
            var batch = new List<PackageRow>();
            foreach (var package in results)
            {
                batch.Add(new PackageRow(package.Id, package.Version, package.Description ?? string.Empty));
            }

            _rows.ReplaceAll(batch);

            if (_rows.Count > 0)
            {
                ShowStatus(string.Empty);
                PackageList.SelectedIndex = 0;
            }
            else
            {
                ShowStatus(L("Dialog.NuGet.NoResults"));
            }
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, isError: true);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private async void OnPackageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateButtons();
        VersionBox.ItemsSource = null;
        if (SelectedPackage is not { } row)
        {
            return;
        }

        try
        {
            var versions = await _restorer.GetVersionsAsync(row.Id, CancellationToken.None);
            VersionBox.ItemsSource = versions;
            var index = -1;
            for (var i = 0; i < versions.Count; i++)
            {
                if (string.Equals(versions[i], row.Version, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            VersionBox.SelectedIndex = index >= 0 ? index : versions.Count > 0 ? 0 : -1;
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, isError: true);
        }
    }

    private async void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        if (SelectedPackage is not { } row)
        {
            return;
        }

        var package = new PackageRef(row.Id, SelectedVersion ?? row.Version);
        await RunAsync(async () =>
        {
            var resolved = await _restorer.DownloadAsync(package, CancellationToken.None);
            ShowStatus(Format("Dialog.NuGet.Downloaded", $"{resolved.Id} {resolved.Version}"));
        });
    }

    private void OnInstallClick(object sender, RoutedEventArgs e)
    {
        if (_tab is null)
        {
            ShowStatus(L("Dialog.NuGet.NoQuery"), isError: true);
            return;
        }

        if (SelectedPackage is not { } row)
        {
            return;
        }

        var version = SelectedVersion ?? row.Version;
        _tab.AddNuGetReference(row.Id, version);
        RefreshInstalled();
        ShowStatus(Format("Dialog.NuGet.InstalledDone", $"{row.Id} {version}"));
    }

    private async void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (_tab is null || InstalledList.SelectedItem is not NuGetReference reference)
        {
            return;
        }

        _tab.RemoveNuGetReference(reference.Id);
        await RunAsync(async () =>
        {
            await _restorer.RemoveAsync(new PackageRef(reference.Id, reference.Version ?? string.Empty), CancellationToken.None);
            ShowStatus(Format("Dialog.NuGet.Removed", reference.Id));
        });
    }

    private async Task RunAsync(Func<Task> operation)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        UpdateButtons();
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, isError: true);
        }
        finally
        {
            _busy = false;
            RefreshInstalled();
        }
    }

    private void RefreshInstalled()
    {
        var references = _tab?.Document.Header.NuGetReferences.ToArray() ?? [];
        InstalledList.ItemsSource = references;
        InstalledList.SelectedIndex = references.Length > 0 ? 0 : -1;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var hasSelection = SelectedPackage is not null;
        SearchButton.IsEnabled = !_busy;
        DownloadButton.IsEnabled = !_busy && hasSelection;
        InstallButton.IsEnabled = !_busy && hasSelection && _tab is not null;
        RemoveButton.IsEnabled = !_busy && _tab is not null && InstalledList.SelectedItem is NuGetReference;
    }

    private void OnInstalledSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void ShowStatus(string message, bool isError = false)
    {
        StatusText.Text = message;
        StatusText.Foreground = isError ? ErrorBrush : InfoBrush;
    }

    private static string L(string key) => LocalizationHub.Current?[key] ?? key;

    private static string Format(string key, string value) =>
        L(key).Replace("{0}", value, StringComparison.Ordinal);

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
