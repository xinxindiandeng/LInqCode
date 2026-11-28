using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Collections;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

public partial class DiagnosticsDialog : Window
{
    private sealed record ErrorRow(
        string TimeText,
        string SourceText,
        string ComponentText,
        string ReportId,
        string Message);

    private readonly IDiagnosticsQuery _query;
    private readonly IDiagnosticsExporter? _exporter;
    private readonly IFileDialogService? _dialogs;
    private readonly BulkObservableCollection<ErrorRow> _rows = [];

    public DiagnosticsDialog(
        IDiagnosticsQuery query,
        IDiagnosticsExporter? exporter,
        IFileDialogService? dialogs)
    {
        ArgumentNullException.ThrowIfNull(query);
        InitializeComponent();
        ThemeManager.ApplyToWindow(this);
        _query = query;
        _exporter = exporter;
        _dialogs = dialogs;
        ErrorList.ItemsSource = _rows;
        ExportButton.IsEnabled = exporter is not null && dialogs is not null;
        RefreshRows();
    }

    private ErrorRow? SelectedRow => ErrorList.SelectedItem as ErrorRow;

    private void RefreshRows()
    {
        var batch = new List<ErrorRow>();
        foreach (var report in _query.Recent(200))
        {
            batch.Add(new ErrorRow(
                report.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"),
                report.Source.ToString(),
                DescribeComponent(report),
                report.ReportId,
                report.Message));
        }

        _rows.ReplaceAll(batch);

        UpdateButtons();
        if (_rows.Count == 0)
        {
            ShowStatus(LocalizationHub.Current?["Dialog.Diagnostics.Empty"] ?? "No errors recorded.");
        }
        else
        {
            ShowStatus(null);
        }
    }

    private static string DescribeComponent(ErrorReport report)
    {
        var parts = new[]
        {
            report.ComponentId,
            report.PluginId is null ? null : "plugin:" + report.PluginId,
            report.DriverId is null ? null : "driver:" + report.DriverId,
            report.ModuleId is null ? null : "module:" + report.ModuleId,
        };
        var text = string.Join(" / ", parts.Where(part => !string.IsNullOrWhiteSpace(part)));
        return string.IsNullOrEmpty(text) ? "-" : text;
    }

    private void UpdateButtons()
    {
        CopyButton.IsEnabled = SelectedRow is not null;
        ExportButton.IsEnabled = _exporter is not null && _dialogs is not null;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshRows();

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not { } row)
        {
            return;
        }

        try
        {
            Clipboard.SetText(row.ReportId);
            var format = LocalizationHub.Current?["Dialog.Diagnostics.Copied"] ?? "Copied ReportId: {0}";
            ShowStatus(string.Format(format, row.ReportId));
        }
        catch (ExternalException exception)
        {
            ShowStatus(exception.Message);
        }
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (_exporter is not { } exporter || _dialogs is not { } dialogs)
        {
            return;
        }

        var localizer = LocalizationHub.Current;
        var path = dialogs.PickSaveFile(
            localizer?["Dialog.Diagnostics.ExportTitle"] ?? "Export Diagnostics",
            "Zip (*.zip)|*.zip",
            $"lp-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        SetBusy(true);
        try
        {
            var result = await exporter.ExportAsync(path);
            var format = localizer?["Dialog.Diagnostics.Exported"] ?? "Exported: {0}";
            ShowStatus(string.Format(format, result));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ShowStatus(exception.Message);
        }
        finally
        {
            SetBusy(false);
            UpdateButtons();
        }
    }

    private void SetBusy(bool busy)
    {
        ErrorList.IsEnabled = !busy;
        CopyButton.IsEnabled = !busy && SelectedRow is not null;
        ExportButton.IsEnabled = !busy && _exporter is not null && _dialogs is not null;
        Cursor = busy ? System.Windows.Input.Cursors.Wait : null;
    }

    private void ShowStatus(string? message)
    {
        StatusText.Text = message ?? string.Empty;
        StatusText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
