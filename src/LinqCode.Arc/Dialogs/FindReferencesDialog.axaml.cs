using Avalonia.Controls;
using Avalonia.Input;
using LinqCode.Abstractions.Semantic;
using LinqCode.Arc.Localization;

namespace LinqCode.Arc.Dialogs;

/// <summary>查找引用结果里的一行：行号 + 该行原文，双击回跳到编辑器对应位置。</summary>
public sealed record ReferenceListItem(string LineText, string Preview, SourceRange Range);

/// <summary>
/// 语义服务的「查找引用」结果列表。只负责展示与挑一个目标；
/// 真正的跳转由编辑器拿到 <see cref="SelectedRange"/> 后执行——对话框不碰编辑器状态。
/// </summary>
public partial class FindReferencesDialog : Window
{
    public FindReferencesDialog()
    {
        InitializeComponent();
    }

    public FindReferencesDialog(IReadOnlyList<ReferenceListItem> items)
        : this(items, title: null, countText: null)
    {
    }

    /// <summary>
    /// 同一个列表也承载「转到成员」：标题与计数由调用方给（成员列表的文案不同，但交互完全一样）。
    /// </summary>
    public FindReferencesDialog(IReadOnlyList<ReferenceListItem> items, string? title, string? countText)
        : this()
    {
        ArgumentNullException.ThrowIfNull(items);

        if (title is not null)
        {
            Title = title;
            HeaderText.Text = title;
        }

        ItemsList.ItemsSource = items;
        EmptyText.IsVisible = items.Count == 0;
        CountText.Text = countText
            ?? ArcLocalizationHub.Current?.Format("Dialog.FindReferences.Count", items.Count)
            ?? $"{items.Count} reference(s) found";
        if (items.Count > 0)
        {
            ItemsList.SelectedIndex = 0;
        }
    }

    /// <summary>用户挑中的目标；直接关闭时为 <see langword="null"/>。</summary>
    public SourceRange? SelectedRange { get; private set; }

    // ponytail: 双击与回车都只有一种结果（跳过去并关窗），不额外加"打开但不关"的开关。
    private void OnItemDoubleTapped(object? sender, TappedEventArgs e) => Accept();

    private void OnItemKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        Accept();
    }

    private void Accept()
    {
        if (ItemsList.SelectedItem is not ReferenceListItem item)
        {
            return;
        }

        SelectedRange = item.Range;
        Close();
    }
}
