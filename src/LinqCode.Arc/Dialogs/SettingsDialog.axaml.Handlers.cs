using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Settings;
using LinqCode.Core.Settings;

namespace LinqCode.Arc.Dialogs;

public partial class SettingsDialog : Window
{
    // 事件：键盘、搜索、翻页、重置、应用、确定、取消。都是薄转发，实体在 Commit。
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (_reloading)
        {
            return;
        }

        _editor.SearchText = SearchBox.Text ?? string.Empty;
        ReloadPages();
    }

    private void OnPageChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_reloading || PageList.SelectedItem is not PageEntry entry)
        {
            return;
        }

        _editor.SelectedPageId = entry.Id;
        BuildItems();
    }

    private void OnResetClick(object? sender, RoutedEventArgs e)
    {
        _editor.ResetAll();
        BuildItems();
        SetStatus(string.Empty, error: false);
    }

    private void OnApplyClick(object? sender, RoutedEventArgs e) => Commit();

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        if (Commit())
        {
            Close(true);
        }
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        _editor.Discard();
        Close(false);
    }
}
