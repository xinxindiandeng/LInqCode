using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LinqCode.Localization;
using LinqCode.UI.Commands;

namespace LinqCode.UI.Dialogs;

/// <summary>命令面板：输入过滤注册表里的命令，回车或双击执行。</summary>
public partial class CommandPaletteDialog : Window
{
    private readonly CommandRegistry _commands;
    private readonly IReadOnlyList<CommandPaletteItem> _items;

    public CommandPaletteDialog(CommandRegistry commands, ILocalizer localizer, string? initialQuery = null)
    {
        InitializeComponent();
        _commands = commands;
        _items = CommandPaletteItem.Create(commands, localizer);
        SearchBox.Text = initialQuery ?? string.Empty;
        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            SearchBox.CaretIndex = SearchBox.Text.Length;
        };
        UpdateResults();
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e) => UpdateResults();

    private void OnClearSearchClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        SearchBox.Focus();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                ExecuteSelected();
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                break;
        }
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e) => ExecuteSelected();

    private void UpdateResults()
    {
        var query = SearchBox.Text.Trim();
        var matches = _items.Where(item => item.Matches(query)).ToArray();
        ResultList.ItemsSource = matches;
        ResultList.SelectedIndex = matches.Length > 0 ? 0 : -1;
        EmptyHint.Visibility = matches.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MoveSelection(int delta)
    {
        if (ResultList.Items.Count == 0)
        {
            return;
        }

        var index = Math.Clamp(ResultList.SelectedIndex + delta, 0, ResultList.Items.Count - 1);
        ResultList.SelectedIndex = index;
        ResultList.ScrollIntoView(ResultList.Items[index]);
    }

    private void ExecuteSelected()
    {
        if (ResultList.SelectedItem is not CommandPaletteItem item)
        {
            return;
        }

        if (_commands.TryExecute(item.Id))
        {
            Close();
        }
    }
}
