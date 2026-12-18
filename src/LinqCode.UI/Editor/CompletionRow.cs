using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using LinqCode.Abstractions.Semantic;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Editor;

/// <summary>
/// 补全列表的一行：把 <see cref="CompletionItem"/> 翻译成界面可直接绑定的属性，
/// 并负责"选中后如何插入"（补括号、多行片段按当前缩进重排、插入符落点）。
/// </summary>
/// <remarks>
/// 【关键取舍】<see cref="Text"/> 只作为 AvalonEdit 的**过滤键**（按输入子串筛选），
/// 真正插入什么由 <see cref="Complete"/> 决定。两者分开后，才能既让列表按名字筛，
/// 又在插入时自动补 <c>()</c> 或把整段片段模板铺开。
/// </remarks>
internal sealed class CompletionRow : ICompletionData, INotifyPropertyChanged
{
    private string _leadingText = string.Empty;
    private string _highlightText = string.Empty;
    private string _restText = string.Empty;

    public CompletionRow(CompletionItem item, int index)
    {
        Item = item;
        Index = index;
        UpdatePrefix(string.Empty);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public CompletionItem Item { get; }

    /// <summary>初始排序位置；用作 <see cref="Priority"/>，让列表顺序不被 AvalonEdit 打乱。</summary>
    public int Index { get; }

    public ImageSource? Image => null;

    /// <summary>过滤键：用户输入的字符按子串匹配这个名字。</summary>
    public string Text => Item.DisplayText;

    public object Content => Item.DisplayText;

    public object Description => BuildDescription();

    /// <summary>数值越大越靠上；用初始排名取负，保证"我们排好的顺序"就是显示顺序。</summary>
    public double Priority => -Index;

    public string Glyph => CompletionVisuals.GlyphFor(Item.Kind);

    public Brush GlyphBrush => CompletionVisuals.BrushFor(Item.Kind, Item.Source);

    /// <summary>命中位置之前的字符（正常色）。</summary>
    public string LeadingText
    {
        get => _leadingText;
        private set => Set(ref _leadingText, value, nameof(LeadingText));
    }

    /// <summary>命中前缀的那一段（加粗强调）。</summary>
    public string HighlightText
    {
        get => _highlightText;
        private set => Set(ref _highlightText, value, nameof(HighlightText));
    }

    /// <summary>命中位置之后的名字部分。</summary>
    public string RestText
    {
        get => _restText;
        private set => Set(ref _restText, value, nameof(RestText));
    }

    public string TypeHint => Item.TypeHint ?? string.Empty;

    /// <summary>重载数量角标，例如 <c>×5</c>；单条重载不显示。</summary>
    public string OverloadText => Item.OverloadCount > 1 ? $"×{Item.OverloadCount}" : string.Empty;

    /// <summary>随着用户继续输入，更新"哪一段是命中的"（前缀变了加粗位置也要跟着走）。</summary>
    public void UpdatePrefix(string prefix)
    {
        var index = prefix.Length == 0
            ? 0
            : Item.DisplayText.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);

        if (index < 0)
        {
            // 前端过滤是按子串做的，理论上不会走到这里；真走到就整条当未命中，别让加粗错位。
            LeadingText = string.Empty;
            HighlightText = string.Empty;
            RestText = Item.DisplayText;
            return;
        }

        LeadingText = Item.DisplayText[..index];
        HighlightText = Item.DisplayText.Substring(index, prefix.Length);
        RestText = Item.DisplayText[(index + prefix.Length)..];
    }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        var document = textArea.Document;
        var start = completionSegment.Offset;
        var follower = start + completionSegment.Length < document.TextLength
            ? document.GetCharAt(start + completionSegment.Length)
            : (char?)null;

        var prepared = CompletionInsertion.Prepare(
            Item.InsertText,
            Item.CaretOffset,
            follower,
            IndentOf(document, start));

        document.Replace(start, completionSegment.Length, prepared.Text);
        textArea.Caret.Offset = start + prepared.CaretOffset;
    }

    /// <summary>取插入点所在行的前导空白，多行片段按它缩进。</summary>
    private static string IndentOf(TextDocument document, int offset)
    {
        var line = document.GetLineByOffset(Math.Clamp(offset, 0, document.TextLength));
        var text = document.GetText(line.Offset, line.Length);
        var end = 0;
        while (end < text.Length && (text[end] == ' ' || text[end] == '\t'))
        {
            end++;
        }

        return text[..end];
    }

    private UIElement BuildDescription()
    {
        var panel = new StackPanel { MaxWidth = 460 };
        panel.Children.Add(new TextBlock
        {
            Text = Item.Detail ?? Item.DisplayText,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = CompletionVisuals.Resolve("ForegroundBrush", Brushes.Black),
        });

        var meta = new List<string> { CompletionVisuals.KindLabel(Item.Kind) };
        if (Item.OverloadCount > 1)
        {
            var count = Item.OverloadCount.ToString(CultureInfo.InvariantCulture);
            meta.Add(LocalizationHub.Current?.Format("Completion.OverloadCount", count)
                ?? $"{count} 个重载");
        }

        if (!string.IsNullOrEmpty(Item.TypeHint))
        {
            meta.Add($"→ {Item.TypeHint}");
        }

        if (!string.IsNullOrEmpty(Item.Documentation))
        {
            panel.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", meta),
                Margin = new Thickness(0, 6, 0, 0),
                FontSize = 11,
                Foreground = CompletionVisuals.Resolve("MutedForegroundBrush", Brushes.Gray),
            });

            panel.Children.Add(new TextBlock
            {
                Text = Item.Documentation,
                Margin = new Thickness(0, 4, 0, 0),
                FontSize = 12,
                MaxWidth = 460,
                TextWrapping = TextWrapping.Wrap,
                Foreground = CompletionVisuals.Resolve("ForegroundBrush", Brushes.Black),
            });

            return panel;
        }

        panel.Children.Add(new TextBlock
        {
            Text = string.Join(" · ", meta),
            Margin = new Thickness(0, 6, 0, 0),
            FontSize = 11,
            Foreground = CompletionVisuals.Resolve("MutedForegroundBrush", Brushes.Gray),
        });

        return panel;
    }

    private void Set(ref string field, string value, string name)
    {
        if (string.Equals(field, value, StringComparison.Ordinal))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
