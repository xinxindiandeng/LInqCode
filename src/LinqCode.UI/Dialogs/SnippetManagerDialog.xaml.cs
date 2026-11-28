using System.IO;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Snippets;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// 用户片段管理：左侧列表，右侧编辑快捷键/说明/模板。
/// </summary>
/// <remarks>
/// 只碰 <see cref="UserSnippetStore"/> 与三个输入框，不做片段展开——展开规则在 <see cref="SnippetText"/>，
/// 这样编辑界面不需要知道 ‸ 是怎么变成光标位置的。
/// </remarks>
public partial class SnippetManagerDialog : Window
{
    private readonly List<CodeSnippet> _snippets;

    /// <summary>正在编辑的原始项；null 表示"新建"。</summary>
    private CodeSnippet? _editing;

    public SnippetManagerDialog()
    {
        InitializeComponent();
        SnippetList.DisplayMemberPath = nameof(Row.Label);
        _snippets = UserSnippetStore.Load().ToList();
        RefreshList(select: null);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SnippetList.SelectedItem is not Row row)
        {
            return;
        }

        _editing = row.Snippet;
        ShortcutBox.Text = row.Snippet.Shortcut;
        DescriptionBox.Text = row.Snippet.Description;
        TemplateBox.Text = row.Snippet.Template;
    }

    private void OnNewClick(object sender, RoutedEventArgs e)
    {
        _editing = null;
        SnippetList.SelectedItem = null;
        ShortcutBox.Text = string.Empty;
        DescriptionBox.Text = string.Empty;
        TemplateBox.Text = string.Empty;
        ShortcutBox.Focus();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var shortcut = ShortcutBox.Text.Trim();
        var description = DescriptionBox.Text.Trim();
        // 模板统一成 \n：落盘后两端与内置模板同一个口径，展开时不必再猜换行风格。
        var template = TemplateBox.Text.Replace("\r\n", "\n").Replace('\r', '\n');

        if (shortcut.Length == 0 || string.IsNullOrWhiteSpace(template))
        {
            ShowMessage("Dialog.Snippet.Required");
            return;
        }

        if (_snippets.Any(item => !ReferenceEquals(item, _editing)
                                  && string.Equals(item.Shortcut, shortcut, StringComparison.OrdinalIgnoreCase)))
        {
            ShowMessage("Dialog.Snippet.Duplicate");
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

        if (!TrySave())
        {
            return;
        }

        RefreshList(snippet);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_editing is null)
        {
            return;
        }

        _snippets.Remove(_editing);
        if (!TrySave())
        {
            return;
        }

        _editing = null;
        RefreshList(select: null);
        OnNewClick(sender, e);
    }

    /// <summary>在模板光标处插入 ‸ 标记；用户不需要知道 U+2038 怎么打。</summary>
    private void OnInsertMarkerClick(object sender, RoutedEventArgs e)
    {
        var index = Math.Clamp(TemplateBox.CaretIndex, 0, TemplateBox.Text.Length);
        TemplateBox.Text = TemplateBox.Text.Insert(index, SnippetCatalog.CaretMark.ToString());
        TemplateBox.CaretIndex = index + 1;
        TemplateBox.Focus();
    }

    private bool TrySave()
    {
        try
        {
            UserSnippetStore.Save(_snippets);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 写失败（只读目录/磁盘满）必须让用户看见，否则以为存上了。
            MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    private void RefreshList(CodeSnippet? select)
    {
        var rows = _snippets.Select(snippet => new Row(snippet)).ToList();
        SnippetList.ItemsSource = rows;
        CountText.Text = LocalizationHub.Current?.Format("Dialog.Snippet.Count", _snippets.Count)
            ?? $"{_snippets.Count} snippet(s)";

        if (select is not null)
        {
            SnippetList.SelectedItem = rows.FirstOrDefault(row => ReferenceEquals(row.Snippet, select));
        }
    }

    private void ShowMessage(string key) =>
        MessageBox.Show(
            this,
            LocalizationHub.Current?[key] ?? key,
            Title,
            MessageBoxButton.OK,
            MessageBoxImage.Information);

    /// <summary>列表行：只负责显示「快捷键 — 说明」。</summary>
    private sealed record Row(CodeSnippet Snippet)
    {
        public string Label => UserSnippetStore.Format(Snippet);
    }
}
