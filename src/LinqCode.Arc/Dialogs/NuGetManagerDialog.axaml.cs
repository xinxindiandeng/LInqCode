using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.NuGet;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// NuGet 引用管理器：搜索包、挑版本、装进当前脚本的头部，或从头部移除。
/// </summary>
/// <remarks>
/// 与 WPF 版同一套行为：安装只改文件头（真正还原发生在运行前），
/// 下载用于提前把包装进本地缓存。所有网络与缓存动作都在服务层，这里只管状态。
/// </remarks>
public partial class NuGetManagerDialog : Window
{
    private sealed record PackageRow(string Id, string Version, string Description);

    // 只保留展示用的字段：界面层不引用 LinqCode.Core，包类型留在服务层内部。
    private sealed record InstalledRow(string Id, string? Version)
    {
        public string Display => Version is null ? Id : $"{Id},{Version}";
    }

    // 设计器/无参构造下为空；实际打开时由带参构造注入。
    private readonly IPackageRestorer? _restorer;
    private readonly ArcDocument? _document;
    private readonly BulkObservableCollection<PackageRow> _rows = [];
    private readonly BulkObservableCollection<InstalledRow> _installed = [];
    private bool _busy;

    public NuGetManagerDialog()
    {
        InitializeComponent();
    }

    public NuGetManagerDialog(IPackageRestorer restorer, ArcDocument? document)
        : this()
    {
        ArgumentNullException.ThrowIfNull(restorer);
        _restorer = restorer;
        _document = document;

        PackageList.ItemsSource = _rows;
        InstalledList.ItemsSource = _installed;
        ShowStatus("", false);
        RefreshInstalled();
        if (_document is null)
        {
            ShowStatus(Loc("Dialog.NuGet.NoQuery"), true);
        }

        Opened += (_, _) => SearchBox.Focus();
        // 打开即拉一份热门包，避免界面一片空白；失败只写状态，不打扰关闭窗口。
        _ = SearchAsync();
    }

    private PackageRow? SelectedPackage => PackageList.SelectedItem as PackageRow;

    private string? SelectedVersion => VersionBox.SelectedItem as string;

    private async void OnSearchClick(object? sender, RoutedEventArgs e) => await SearchAsync();

    private void OnSearchBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = SearchAsync();
        }
    }

    private async Task SearchAsync()
    {
        if (_busy || _restorer is null)
        {
            return;
        }

        _busy = true;
        VersionBox.ItemsSource = null;
        UpdateButtons();
        ShowStatus(Loc("Dialog.NuGet.Searching"), false);
        try
        {
            var results = await _restorer.SearchAsync(SearchBox.Text ?? string.Empty, CancellationToken.None);
            _rows.ReplaceAll(results
                .Select(package => new PackageRow(package.Id, package.Version, package.Description ?? string.Empty))
                .ToArray());

            if (_rows.Count > 0)
            {
                ShowStatus("", false);
                PackageList.SelectedIndex = 0;
            }
            else
            {
                ShowStatus(Loc("Dialog.NuGet.NoResults"), false);
            }
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private async void OnPackageSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        UpdateButtons();
        VersionBox.ItemsSource = null;
        if (SelectedPackage is not { } row || _restorer is not { } restorer)
        {
            return;
        }

        try
        {
            var versions = await restorer.GetVersionsAsync(row.Id, CancellationToken.None);
            VersionBox.ItemsSource = versions;
            VersionBox.SelectedIndex = versions.Count > 0 ? 0 : -1;
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private async void OnDownloadClick(object? sender, RoutedEventArgs e)
    {
        if (SelectedPackage is not { } row || _restorer is not { } restorer)
        {
            return;
        }

        var package = new PackageRef(row.Id, SelectedVersion ?? row.Version);
        await RunAsync(async () =>
        {
            var resolved = await restorer.DownloadAsync(package, CancellationToken.None);
            ShowStatus(Format("Dialog.NuGet.Downloaded", $"{resolved.Id} {resolved.Version}"), false);
        });
    }

    private async void OnInstallClick(object? sender, RoutedEventArgs e)
    {
        if (_document is not { } document)
        {
            ShowStatus(Loc("Dialog.NuGet.NoQuery"), true);
            return;
        }

        if (SelectedPackage is not { } row)
        {
            return;
        }

        var version = SelectedVersion ?? row.Version;
        document.AddNuGetReference(row.Id, version);
        RefreshInstalled();
        ShowStatus(Format("Dialog.NuGet.InstalledDone", $"{row.Id} {version}"), false);

        // 顺手还原一次：补全与诊断马上认得新包，下载失败也在这时暴露，而不是等到运行。
        await RunAsync(() => document.RestoreNuGetAsync());
    }

    private async void OnRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (_document is not { } document
            || _restorer is not { } restorer
            || InstalledList.SelectedItem is not { } selected
            || selected is not InstalledRow row)
        {
            return;
        }

        document.RemoveNuGetReference(row.Id);
        await RunAsync(async () =>
        {
            await restorer.RemoveAsync(
                new PackageRef(row.Id, row.Version ?? string.Empty),
                CancellationToken.None);
            await document.RestoreNuGetAsync();
            ShowStatus(Format("Dialog.NuGet.Removed", row.Id), false);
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
            ShowStatus(ex.Message, true);
        }
        finally
        {
            _busy = false;
            RefreshInstalled();
        }
    }

    private void RefreshInstalled()
    {
        _installed.ReplaceAll((_document?.NuGetReferences ?? [])
            .Select(reference => new InstalledRow(reference.Id, reference.Version))
            .ToArray());

        InstalledList.SelectedIndex = _installed.Count > 0 ? 0 : -1;
        UpdateButtons();
    }

    private void OnInstalledSelectionChanged(object? sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var hasSelection = SelectedPackage is not null;
        SearchButton.IsEnabled = !_busy;
        DownloadButton.IsEnabled = !_busy && hasSelection;
        InstallButton.IsEnabled = !_busy && hasSelection && _document is not null;
        RemoveButton.IsEnabled = !_busy && _document is not null && InstalledList.SelectedItem is InstalledRow;
    }

    /// <summary>状态行：常态用默认前景色，失败才换成主题里的 ErrorBrush。</summary>
    private void ShowStatus(string message, bool isError)
    {
        StatusText.Text = message;
        StatusText.Foreground = isError ? ErrorBrush : null;
    }

    private IBrush ErrorBrush => Avalonia.Application.Current is { } app
        && app.TryFindResource("ErrorBrush", ActualThemeVariant, out var value)
        && value is IBrush brush
            ? brush
            : Brushes.IndianRed;

    private static string Loc(string key) => ArcLocalizationHub.Current?[key] ?? key;

    private static string Format(string key, string value) =>
        Loc(key).Replace("{0}", value, StringComparison.Ordinal);
}
