using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LinqCode.UI.Results;

/// <summary>语法树只读视图：树形引导线弱化、节点种类着色、标记与字符串使用高亮色。</summary>
public partial class SyntaxTextView : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(SyntaxTextView),
        new PropertyMetadata(string.Empty, OnRenderOptionChanged));

    public static readonly DependencyProperty ShowNodesProperty = DependencyProperty.Register(
        nameof(ShowNodes),
        typeof(bool),
        typeof(SyntaxTextView),
        new PropertyMetadata(true, OnRenderOptionChanged));

    public static readonly DependencyProperty ShowTokensProperty = DependencyProperty.Register(
        nameof(ShowTokens),
        typeof(bool),
        typeof(SyntaxTextView),
        new PropertyMetadata(true, OnRenderOptionChanged));

    public SyntaxTextView()
    {
        InitializeComponent();
        Render();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool ShowNodes
    {
        get => (bool)GetValue(ShowNodesProperty);
        set => SetValue(ShowNodesProperty, value);
    }

    public bool ShowTokens
    {
        get => (bool)GetValue(ShowTokensProperty);
        set => SetValue(ShowTokensProperty, value);
    }

    public static bool IsTokenLine(string line)
    {
        var rest = line.TrimStart('│', '├', '└', '─', ' ');
        var separator = rest.IndexOf("  ", StringComparison.Ordinal);
        var kind = separator >= 0 ? rest[..separator] : rest;
        return kind.EndsWith("Token", StringComparison.Ordinal);
    }

    private static void OnRenderOptionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SyntaxTextView)d).Render();

    private void Render()
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = Viewer.FontFamily,
            FontSize = Viewer.FontSize,
            Foreground = Viewer.Foreground,
        };

        var text = Text ?? string.Empty;
        var maxLength = 0;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (!ShouldShow(line))
            {
                continue;
            }

            maxLength = Math.Max(maxLength, line.Length);
            var paragraph = new Paragraph
            {
                Margin = new Thickness(0),
                LineHeight = 18,
            };

            if (line.Length == 0)
            {
                paragraph.Inlines.Add(new Run(" "));
            }
            else
            {
                AppendLine(paragraph, line);
            }

            document.Blocks.Add(paragraph);
        }

        // RichTextBox 默认按视口宽度换行，显式给出内容宽度以获得横向滚动。
        document.PageWidth = Math.Max(320, (maxLength * Viewer.FontSize * 0.62) + 40);
        Viewer.Document = document;
    }

    private static void AppendLine(Paragraph paragraph, string line)
    {
        var guideEnd = 0;
        while (guideEnd < line.Length && IsGuide(line[guideEnd]))
        {
            guideEnd++;
        }

        if (guideEnd > 0)
        {
            AddRun(paragraph, line[..guideEnd], "MutedForegroundBrush");
        }

        var rest = line[guideEnd..];
        var separator = rest.IndexOf("  ", StringComparison.Ordinal);
        var kind = separator >= 0 ? rest[..separator] : rest;
        var detail = separator >= 0 ? rest[(separator + 2)..] : string.Empty;

        if (kind.Length > 0)
        {
            AddRun(paragraph, kind, "DisassemblyHeaderBrush");
        }

        if (detail.Length > 0)
        {
            if (separator >= 0)
            {
                paragraph.Inlines.Add(new Run("  "));
            }

            var brush = detail.StartsWith('"') || detail.StartsWith('\'')
                ? "SyntaxStringBrush"
                : kind.EndsWith("Token", StringComparison.Ordinal)
                    ? "SyntaxTokenBrush"
                    : "ForegroundBrush";
            AddRun(paragraph, detail, brush);
        }
    }

    private bool ShouldShow(string line)
    {
        if (line.Length == 0)
        {
            return true;
        }

        return IsTokenLine(line) ? ShowTokens : ShowNodes;
    }

    private static bool IsGuide(char value) => value is '│' or '├' or '└' or '─' or ' ';

    private static void AddRun(Paragraph paragraph, string text, string brushKey)
    {
        var run = new Run(text);
        run.SetResourceReference(TextElement.ForegroundProperty, brushKey);
        paragraph.Inlines.Add(run);
    }
}
