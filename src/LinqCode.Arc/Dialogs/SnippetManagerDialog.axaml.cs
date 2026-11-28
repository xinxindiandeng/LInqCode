using Avalonia.Controls;
using Avalonia.Interactivity;
using LinqCode.Abstractions.Snippets;
using LinqCode.Arc.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>
/// 用户片段管理：左侧列表，右侧编辑快捷键/说明/模板。
/// </summary>
/// <remarks>
/// 只碰 <see cref="UserSnippetStore"/> 与三个输入框，不做片段展开——展开规则在 <see cref="SnippetText"/>，
/// 与 WPF 端同一份实现。
/// </remarks>
public partial class SnippetManagerDialog : Window
{
    private readonly List<CodeSnippet> _snippets;

    /// <summary>正在编辑的原始项；null 表示"新建"。</summary>
    private CodeSnippet? _editing;

    public SnippetManagerDialog()
    {
        InitializeComponent();
        _snippets = UserSnippetStore.Load().ToList();
        RefreshList(select: null);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // 列表项就是「快捷键 — 说明」字符串，按选中下标回取片段，不引入可绑定的行类型。
        var index = SnippetList.SelectedIndex;
        if (index < 0 || index >= _snippets.Count)
        {
            return;
        }

        _editing = _snippets[index];
        ShortcutBox.Text = _editing.Shortcut;
        DescriptionBox.Text = _editing.Description;
        TemplateBox.Text = _editing.Template;
    }

    private void OnNewClick(object? sender, RoutedEventArgs e)
    {
        _editing = null;
        SnippetList.SelectedItem = null;
        ShortcutBox.Text = string.Empty;
        DescriptionBox.Text = string.Empty;
        TemplateBox.Text = string.Empty;
        ShortcutBox.Focus();
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        var shortcut = ShortcutBox.Text?.Trim() ?? string.Empty;
        var description = DescriptionBox.Text?.Trim() ?? string.Empty;
        // 模板统一成 \n：落盘后两端与内置模板同一个口径，展开时不必再猜换行风格。
        var template = (TemplateBox.Text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');

        if (shortcut.Length == 0 || string.IsNullOrWhiteSpace(template))
        {
            await ShowMessageAsync("Dialog.Snippet.Required").ConfigureAwait(true);
            return;
        }

        if (_snippets.Any(item => !ReferenceEquals(item, _editing)
                                  && string.Equals(item.Shortcut, shortcut, StringComparison.OrdinalIgnoreCase)))
        {
            await ShowMessageAsync("Dialog.Snippet.Duplicate").ConfigureAwait(true);
            return;
        }

        var snippet = new CodeSnippet(shortcut, description.Length == 0 ? shortcut : description, template);
        var index = _editing is null ? -1 : _snippets.IndexOf(_editing);
        if (index >= 0)
        {
            _snippets[index] = snippet;
        }
        else
        {
            _snippets.Add(snippet);
        }

        if (!await TrySaveAsync().ConfigureAwait(true))
        {
            return;
        }

        _editing = snippet;
        RefreshList(snippet);
    }

    private async void OnDeleteClick(object? sender, RoutedEventArgs e)
    {
        if (_editing is null)
        {
            return;
        }

        var index = _snippets.IndexOf(_editing);
        if (index < 0)
        {
            return;
        }

        _snippets.RemoveAt(index);
        if (!await TrySaveAsync().ConfigureAwait(true))
        {
            return;
        }

        _editing = null;
        RefreshList(select: null);
        OnNewClick(sender, e);
    }

    /// <summary>在模板光标处插入 ‸ 标记；用户不需要知道 U+2038 怎么打。</summary>
    private void OnInsertMarkerClick(object? sender, RoutedEventArgs e)
    {
        var text = TemplateBox.Text ?? string.Empty;
        var index = Math.Clamp(TemplateBox.CaretIndex, 0, text.Length);
        TemplateBox.Text = text.Insert(index, SnippetCatalog.CaretMark.ToString());
        TemplateBox.CaretIndex = index + 1;
        TemplateBox.Focus();
    }

    private async Task<bool> TrySaveAsync()
    {
        try
        {
            UserSnippetStore.Save(_snippets);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 写失败（只读目录/磁盘满）必须让用户看见，否则以为存上了。
            await ShowMessageAsync(ex.Message).ConfigureAwait(true);
            return false;
        }
    }

    private void RefreshList(CodeSnippet? select)
    {
        SnippetList.ItemsSource = _snippets.Select(UserSnippetStore.Format).ToList();
        CountText.Text = ArcLocalizationHub.Current?.Format("Dialog.Snippet.Count", _snippets.Count)
            ?? $"{_snippets.Count} snippet(s)";

        if (select is not null)
        {
            SnippetList.SelectedIndex = _snippets.IndexOf(select);
        }
    }

    private async Task ShowMessageAsync(string key) =>
        await MessageDialog.ShowAsync(
            this,
            ArcLocalizationHub.Current?[key] ?? key).ConfigureAwait(true);
}
