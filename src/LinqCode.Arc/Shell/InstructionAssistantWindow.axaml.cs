using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Instructions;
using LinqCode.Localization;

namespace LinqCode.Arc.Shell;

/// <summary>指令助手：检索 IL / x64 指令，展示语法、示例、伪代码与逐行讲解。</summary>
public partial class InstructionAssistantWindow : Window
{
    private readonly ArcInstructionService _service;

    public InstructionAssistantWindow()
        : this(new ArcInstructionService())
    {
    }

    public InstructionAssistantWindow(ArcInstructionService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        _service = service;
        InitializeComponent();

        SetBox.ItemsSource = service.SetFilters;
        SetBox.SelectedIndex = 0;
        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            Refresh();
        };
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => Refresh();

    private void OnFilterChanged(object? sender, SelectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (ResultList is null || SearchBox is null)
        {
            return;
        }

        var query = SearchBox.Text;
        var filter = SetBox?.SelectedItem as string;
        var results = _service.Search(query, filter);

        ResultList.ItemsSource = results;
        EmptyHint.IsVisible = results.Count == 0;

        if (results.Count > 0)
        {
            ResultList.SelectedIndex = 0;
        }
        else
        {
            ShowDetail(null);
        }
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e) =>
        ShowDetail(ResultList.SelectedItem as ArcInstruction);

    private void ShowDetail(ArcInstruction? instruction)
    {
        DetailScroll.IsVisible = instruction is not null;
        EmptyDetail.IsVisible = instruction is null;
        CopyExampleButton.IsEnabled = instruction is not null;

        if (instruction is null)
        {
            StatusText.Text = string.Empty;
            return;
        }

        MnemonicText.Text = instruction.Mnemonic;
        SetText.Text = instruction.SetLabel;
        CategoryText.Text = instruction.Category;
        SummaryText.Text = instruction.Summary;
        DescriptionText.Text = instruction.Description;
        SyntaxText.Text = instruction.Syntax;
        ExampleText.Text = instruction.Example;
        PseudocodeText.Text = instruction.Pseudocode;

        NotesPanel.IsVisible = !string.IsNullOrWhiteSpace(instruction.Notes);
        NotesText.Text = instruction.Notes ?? string.Empty;

        AliasesPanel.IsVisible = instruction.Aliases.Count > 0;
        AliasesText.Text = string.Join("，", instruction.Aliases);

        WalkthroughPanel.IsVisible = instruction.Walkthrough.Count > 0;
        WalkthroughList.ItemsSource = instruction.Walkthrough;

        StatusText.Text = string.Empty;
        DetailScroll.Offset = default;
    }

    private async void OnCopyExampleClick(object? sender, RoutedEventArgs e)
    {
        if (ExampleText?.Text is not { Length: > 0 } example)
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            StatusText.Text = Loc?["InstructionAssistant.CopyFailed"] ?? "剪贴板不可用。";
            return;
        }

        var transfer = new Avalonia.Input.DataTransfer();
        transfer.Add(Avalonia.Input.DataTransferItem.CreateText(example));
        try
        {
            await clipboard.SetDataAsync(transfer);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // 剪贴板被别的进程占住或平台不支持：给回执，别让 async void 把它抛进全局兜底。
            StatusText.Text = Loc?["InstructionAssistant.CopyFailed"] ?? "剪贴板不可用。";
            return;
        }

        StatusText.Text = Loc?["InstructionAssistant.Copied"] ?? "示例已复制到剪贴板。";
    }

    private static ILocalizer? Loc => ArcLocalizationHub.Current;
}
