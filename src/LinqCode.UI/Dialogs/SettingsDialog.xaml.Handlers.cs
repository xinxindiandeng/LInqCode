using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Core.Settings;
using LinqCode.Localization;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;
using WpfGrid = System.Windows.Controls.Grid;

namespace LinqCode.UI.Dialogs;

public partial class SettingsDialog : Window
{
    // 事件：键盘、搜索、翻页、重置、应用、确定、取消。
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_reloading)
        {
            return;
        }

        _editor.SearchText = SearchBox.Text;
        ReloadPages();
    }

    private void OnPageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_reloading || PageList.SelectedItem is not PageEntry entry)
        {
            return;
        }

        _editor.SelectedPageId = entry.Id;
        BuildItems();
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        _editor.ResetAll();
        BuildItems();
        StatusText.Foreground = MutedBrush();
        StatusText.Text = string.Empty;
    }

    private void OnApplyClick(object sender, RoutedEventArgs e) => Commit();

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        if (Commit())
        {
            DialogResult = true;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        _editor.Discard();
        DialogResult = false;
    }
}
