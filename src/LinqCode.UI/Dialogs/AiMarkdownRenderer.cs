using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using LinqCode.Abstractions.Ai;
using LinqCode.UI.Localization;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Dialogs;

/// <summary>轻量 Markdown 渲染：标题、列表、引用、行内强调与代码块；不创建超链接，避免外部内容触发导航。</summary>
internal static class AiMarkdownRenderer
{
    public static void Replace(FlowDocument document, Paragraph placeholder, string text)
    {
        var last = (Block)placeholder;
        var blocks = Parse(document, text);
        foreach (var block in blocks)
        {
            document.Blocks.InsertAfter(last, block);
            last = block;
        }

        document.Blocks.Remove(placeholder);
    }

    private static List<Block> Parse(FlowDocument document, string text)
    {
        var blocks = new List<Block>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var paragraphLines = new List<string>();
        var code = new List<string>();
        var inCode = false;

        void FlushParagraph()
        {
            if (paragraphLines.Count == 0)
            {
                return;
            }

            var paragraph = new Paragraph { Margin = new Thickness(0, 2, 0, 6) };
            for (var index = 0; index < paragraphLines.Count; index++)
            {
                if (index > 0)
                {
                    paragraph.Inlines.Add(new LineBreak());
                }

                AppendInline(paragraph, paragraphLines[index], document);
            }

            blocks.Add(paragraph);
            paragraphLines.Clear();
        }

        foreach (var line in lines)
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (inCode)
                {
                    blocks.Add(CodeBlock(string.Join('\n', code), document));
                    code.Clear();
                    inCode = false;
                }
                else
                {
                    FlushParagraph();
                    inCode = true;
                }

                continue;
            }

            if (inCode)
            {
                code.Add(line);
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                FlushParagraph();
                continue;
            }

            var trimmed = line.TrimStart();
            if (trimmed.StartsWith('#'))
            {
                FlushParagraph();
                var level = trimmed.TakeWhile(character => character == '#').Count();
                var heading = new Paragraph(new Run(trimmed[level..].Trim()))
                {
                    Margin = new Thickness(0, 8, 0, 4),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = level <= 1 ? 16 : level == 2 ? 14.5 : 13,
                };
                blocks.Add(heading);
                continue;
            }

            if (trimmed.StartsWith("> ", StringComparison.Ordinal))
            {
                FlushParagraph();
                var quote = new Paragraph(new Run(trimmed[2..]))
                {
                    Margin = new Thickness(8, 2, 0, 4),
                    Padding = new Thickness(8, 2, 4, 2),
                    BorderBrush = FindBrush(document, "MutedForegroundBrush", Brushes.Gray),
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    Foreground = FindBrush(document, "MutedForegroundBrush", Brushes.Gray),
                };
                blocks.Add(quote);
                continue;
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal) ||
                trimmed.StartsWith("* ", StringComparison.Ordinal))
            {
                FlushParagraph();
                var item = new Paragraph { Margin = new Thickness(12, 1, 0, 1) };
                item.Inlines.Add(new Run("• "));
                AppendInline(item, trimmed[2..], document);
                blocks.Add(item);
                continue;
            }

            paragraphLines.Add(line);
        }

        if (inCode)
        {
            blocks.Add(CodeBlock(string.Join('\n', code), document));
        }

        FlushParagraph();
        if (blocks.Count == 0)
        {
            blocks.Add(new Paragraph(new Run(string.Empty)));
        }

        return blocks;
    }

    private static Paragraph CodeBlock(string text, FlowDocument document)
    {
        var paragraph = new Paragraph(new Run(text))
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            Padding = new Thickness(8),
            Margin = new Thickness(0, 4, 0, 6),
            Background = FindBrush(document, "PanelBrush", Brushes.Transparent),
            BorderBrush = FindBrush(document, "BorderBrush", Brushes.Gray),
            BorderThickness = new Thickness(1),
        };
        return paragraph;
    }

    private static void AppendInline(Paragraph paragraph, string text, FlowDocument document)
    {
        var index = 0;
        while (index < text.Length)
        {
            if (text[index] == '`')
            {
                var end = text.IndexOf('`', index + 1);
                if (end > index)
                {
                    paragraph.Inlines.Add(new Run(text[(index + 1)..end])
                    {
                        FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                        Background = FindBrush(document, "PanelBrush", Brushes.Transparent),
                    });
                    index = end + 1;
                    continue;
                }
            }

            if (index + 1 < text.Length && text[index] == '*' && text[index + 1] == '*')
            {
                var end = text.IndexOf("**", index + 2, StringComparison.Ordinal);
                if (end > index)
                {
                    paragraph.Inlines.Add(new Bold(new Run(text[(index + 2)..end])));
                    index = end + 2;
                    continue;
                }
            }

            if (text[index] == '*')
            {
                var end = text.IndexOf('*', index + 1);
                if (end > index)
                {
                    paragraph.Inlines.Add(new Italic(new Run(text[(index + 1)..end])));
                    index = end + 1;
                    continue;
                }
            }

            var next = text.IndexOfAny(['`', '*'], index);
            if (next < 0)
            {
                paragraph.Inlines.Add(new Run(text[index..]));
                break;
            }

            if (next == index)
            {
                next++;
            }

            paragraph.Inlines.Add(new Run(text[index..next]));
            index = next;
        }
    }

    private static Brush FindBrush(FrameworkContentElement element, string key, Brush fallback) =>
        element.TryFindResource(key) as Brush ?? fallback;
}
