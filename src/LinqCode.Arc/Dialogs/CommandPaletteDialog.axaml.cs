using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace LinqCode.Arc.Dialogs;

/// <summary>命令面板里的一条：显示文案、快捷键提示、执行动作。</summary>
/// <remarks>
/// 不引入 WPF 那套命令注册表：Arc 的菜单动作已经是 code-behind 方法，
/// 再抽一层注册表只会多一份需要同步的清单。这里的列表本身就是面板的数据源。
/// </remarks>
public sealed record PaletteCommand(string Label, string Gesture, Action Run, string Keywords = "")
{
    /// <summary>与 WPF 面板同口径：按显示文案或快捷键匹配，不区分大小写。</summary>
    public bool Matches(string query) =>
        query.Length == 0
        || Label.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Gesture.Contains(query, StringComparison.OrdinalIgnoreCase)
        || Keywords.Contains(query, StringComparison.OrdinalIgnoreCase);
}

/// <summary>命令面板：输入过滤命令，回车或双击执行。</summary>
public partial class CommandPaletteDialog : Window
{
    private readonly IReadOnlyList<PaletteCommand> _commands;

    /// <summary>XAML 运行时加载要求公开无参构造；实际使用带命令列表的重载。</summary>
    public CommandPaletteDialog()
        : this([])
    {
    }

    public CommandPaletteDialog(IReadOnlyList<PaletteCommand> commands, string? initialQuery = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        InitializeComponent();
        _commands = commands;
        SearchBox.Text = initialQuery ?? string.Empty;
        Opened += (_, _) =>
        {
            SearchBox.Focus();
            SearchBox.CaretIndex = SearchBox.Text?.Length ?? 0;
        };
        UpdateResults();
    }

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e) => UpdateResults();

    private void OnClearSearchClick(object? sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        SearchBox.Focus();
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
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

    private void OnResultDoubleTapped(object? sender, TappedEventArgs e) => ExecuteSelected();

    private void UpdateResults()
    {
        var query = (SearchBox.Text ?? string.Empty).Trim();
        var matches = _commands.Where(item => item.Matches(query)).ToList();
        ResultList.ItemsSource = matches;
        ResultList.SelectedIndex = matches.Count > 0 ? 0 : -1;
        EmptyHint.IsVisible = matches.Count == 0;
        ClearSearchButton.IsVisible = (SearchBox.Text ?? string.Empty).Length > 0;
    }

    private void MoveSelection(int delta)
    {
        if (ResultList.ItemCount == 0)
        {
            return;
        }

        ResultList.SelectedIndex = Math.Clamp(ResultList.SelectedIndex + delta, 0, ResultList.ItemCount - 1);
        ResultList.ScrollIntoView(ResultList.SelectedIndex);
    }

    private void ExecuteSelected()
    {
        if (ResultList.SelectedItem is not PaletteCommand command)
        {
            return;
        }

        // 先关面板再执行：命令经常打开模态对话框，留着面板会让 owner 叠两层。
        Close();
        command.Run();
    }
}
