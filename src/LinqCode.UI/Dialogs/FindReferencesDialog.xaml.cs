using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Dialogs;

/// <summary>查找引用结果里的一行：行号 + 该行原文，双击跳回编辑器对应位置。</summary>
/// <param name="LineText">已格式化的行号（带冒号），避免模板里再拼字符串。</param>
/// <param name="Preview">该行去掉首尾空白后的文本。</param>
/// <param name="Range">引用在文档里的区间，跳转直接用。</param>
public sealed record ReferenceListItem(string LineText, string Preview, SourceRange Range);

/// <summary>
/// 语义服务的「查找引用」结果列表。只负责展示与挑一个目标；
/// 真正的跳转由编辑器拿到 <see cref="SelectedRange"/> 后执行——对话框不碰编辑器状态。
/// </summary>
public partial class FindReferencesDialog : Window
{
    public FindReferencesDialog(IReadOnlyList<ReferenceListItem> items)
        : this(items, title: null, countText: null)
    {
    }

    /// <summary>
    /// 同一个列表也承载「转到成员」：标题与计数由调用方给（成员列表的文案不同，但交互完全一样）。
    /// </summary>
    public FindReferencesDialog(IReadOnlyList<ReferenceListItem> items, string? title, string? countText)
    {
        ArgumentNullException.ThrowIfNull(items);
        InitializeComponent();

        if (title is not null)
        {
            HeaderText.Text = title;
        }

        ItemsList.ItemsSource = items;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = countText
            ?? LocalizationHub.Current?.Format("Dialog.FindReferences.Count", items.Count)
            ?? $"{items.Count} reference(s) found";

        if (items.Count > 0)
        {
            ItemsList.SelectedIndex = 0;
        }

        Loaded += (_, _) => ItemsList.Focus();
    }

    /// <summary>用户挑中的目标；取消关闭时为 <see langword="null"/>。</summary>
    public SourceRange? SelectedRange { get; private set; }

    // ponytail: 双击与回车都只有一种结果（跳过去并关窗），不额外加"打开但不关"的开关。
    private void OnItemDoubleClick(object sender, MouseButtonEventArgs e) => Accept();

    private void OnItemKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Accept();
        }
    }

    private void Accept()
    {
        if (ItemsList.SelectedItem is not ReferenceListItem item)
        {
            return;
        }

        SelectedRange = item.Range;
        DialogResult = true;
    }
}
