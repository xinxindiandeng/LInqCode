using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LinqCode.Core.Instructions;
using LinqCode.Localization;

namespace LinqCode.InstructionAssistant;

/// <summary>指令助手独立窗口：按助记符、分类或说明搜索 IL / x64 指令并展示用法与示例。</summary>
public partial class InstructionAssistantWindow : Window
{
    private readonly InstructionCatalog _catalog;
    private readonly ILocalizer _localizer;
    private InstructionEntry? _selected;

    public InstructionAssistantWindow(ILocalizer localizer, InstructionCatalog? catalog = null)
    {
        InitializeComponent();
        _localizer = localizer;
        _catalog = catalog ?? InstructionCatalog.Default;
        SetFilter.SelectedIndex = 0;
        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            UpdateSearchHint();
        };
    }

    private InstructionSet? SelectedSet => SetFilter.SelectedItem switch
    {
        ComboBoxItem { Tag: "il" } => InstructionSet.Il,
        ComboBoxItem { Tag: "x64" } => InstructionSet.X64,
        _ => null,
    };

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateSearchHint();
        UpdateResults();
    }

    private void OnSetFilterChanged(object sender, SelectionChangedEventArgs e) => UpdateResults();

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
            case Key.Escape:
                Close();
                break;
        }
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }

    private void OnResultSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ShowDetail(ResultList.SelectedItem as InstructionEntry);

    private void UpdateResults()
    {
        var matches = _catalog.Search(SearchBox.Text, SelectedSet);
        ResultList.ItemsSource = matches;
        CountText.Text = _localizer.Format("InstructionAssistant.Count", matches.Count);
        EmptyHint.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (matches.Count == 0)
        {
            ResultList.SelectedIndex = -1;
            ShowDetail(null);
            return;
        }

        if (ResultList.SelectedItem is not InstructionEntry selected || !matches.Contains(selected))
        {
            ResultList.SelectedIndex = 0;
        }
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

    private void ShowDetail(InstructionEntry? entry)
    {
        _selected = entry;
        var hasEntry = entry is not null;
        DetailScroll.Visibility = hasEntry ? Visibility.Visible : Visibility.Collapsed;
        EmptyDetail.Visibility = hasEntry ? Visibility.Collapsed : Visibility.Visible;
        CopyExampleButton.IsEnabled = hasEntry;
        CopyStatusText.Text = string.Empty;
        if (entry is null)
        {
            return;
        }

        MnemonicText.Text = entry.Mnemonic;
        SetText.Text = entry.Set == InstructionSet.Il
            ? _localizer["InstructionAssistant.Set.Il"]
            : _localizer["InstructionAssistant.Set.X64"];
        CategoryText.Text = entry.Category;
        SummaryText.Text = entry.Summary;
        DescriptionText.Text = entry.Description;
        SyntaxText.Text = entry.Syntax;
        ExampleText.Text = entry.Example;
        PseudocodeText.Text = entry.Pseudocode;

        var walkthrough = _catalog.ExplainExample(entry);
        WalkthroughList.ItemsSource = walkthrough;
        WalkthroughPanel.Visibility = walkthrough.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        NotesPanel.Visibility = entry.Notes is null ? Visibility.Collapsed : Visibility.Visible;
        NotesText.Text = entry.Notes ?? string.Empty;

        AliasesPanel.Visibility = entry.Aliases.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AliasesText.Text = string.Join(", ", entry.Aliases);
    }

    private void UpdateSearchHint() =>
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnCopyExampleClick(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } entry)
        {
            return;
        }

        try
        {
            Clipboard.SetText(entry.Example);
            CopyStatusText.Text = _localizer["InstructionAssistant.Copied"];
        }
        catch (Exception)
        {
            CopyStatusText.Text = _localizer["InstructionAssistant.CopyFailed"];
        }
    }
}
