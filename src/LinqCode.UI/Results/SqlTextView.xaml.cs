using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LinqCode.UI.Results;

/// <summary>SQL 结果只读视图：关键字、字符串、注释与参数使用主题画刷着色。</summary>
public partial class SqlTextView : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(SqlTextView),
        new PropertyMetadata(string.Empty, OnTextChanged));

    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "FROM", "WHERE", "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE",
        "CREATE", "ALTER", "DROP", "TABLE", "VIEW", "INDEX", "PROCEDURE", "FUNCTION", "TRIGGER",
        "GO", "OUTPUT", "JOIN", "INNER", "LEFT", "RIGHT", "OUTER", "CROSS", "APPLY", "ON",
        "AND", "OR", "NOT", "NULL", "IS", "IN", "EXISTS", "LIKE", "BETWEEN", "AS", "DISTINCT",
        "TOP", "GROUP", "BY", "ORDER", "HAVING", "UNION", "ALL", "CASE", "WHEN", "THEN", "ELSE",
        "END", "BEGIN", "COMMIT", "ROLLBACK", "TRANSACTION", "DECLARE", "EXEC", "EXECUTE", "USE",
        "PRIMARY", "KEY", "FOREIGN", "REFERENCES", "DEFAULT", "IDENTITY", "CONSTRAINT", "UNIQUE",
        "RETURN", "RETURNS", "ASC", "DESC", "LIMIT", "OFFSET", "FETCH", "NEXT", "ROWS", "ONLY",
        "OVER", "PARTITION", "CAST", "CONVERT", "COALESCE", "ISNULL", "COUNT", "SUM", "MIN",
        "MAX", "AVG", "GETDATE", "DATEADD", "DATEDIFF", "YEAR", "MONTH", "DAY", "WITH", "NOLOCK",
    };

    public SqlTextView()
    {
        InitializeComponent();
        Render();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((SqlTextView)d).Render();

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
        var inBlockComment = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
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
                AppendLine(paragraph, line, ref inBlockComment);
            }

            document.Blocks.Add(paragraph);
        }

        document.PageWidth = Math.Max(320, (maxLength * Viewer.FontSize * 0.62) + 40);
        Viewer.Document = document;
    }

    private static void AppendLine(Paragraph paragraph, string line, ref bool inBlockComment)
    {
        var index = 0;
        while (index < line.Length)
        {
            if (inBlockComment)
            {
                var close = line.IndexOf("*/", index, StringComparison.Ordinal);
                var stop = close < 0 ? line.Length : close + 2;
                Add(paragraph, line[index..stop], "RunBrush", italic: true);
                index = stop;
                inBlockComment = close < 0;
                continue;
            }

            var current = line[index];
            if (current == '-' && index + 1 < line.Length && line[index + 1] == '-')
            {
                Add(paragraph, line[index..], "RunBrush", italic: true);
                return;
            }

            if (current == '/' && index + 1 < line.Length && line[index + 1] == '*')
            {
                inBlockComment = true;
                continue;
            }

            if (current == '\'')
            {
                var end = index + 1;
                while (end < line.Length)
                {
                    if (line[end] != '\'')
                    {
                        end++;
                        continue;
                    }

                    if (end + 1 < line.Length && line[end + 1] == '\'')
                    {
                        end += 2;
                        continue;
                    }

                    end++;
                    break;
                }

                Add(paragraph, line[index..end], "SyntaxTokenBrush", italic: false);
                index = end;
                continue;
            }

            if (current == '[')
            {
                var close = line.IndexOf(']', index + 1);
                var stop = close < 0 ? line.Length : close + 1;
                Add(paragraph, line[index..stop], "SyntaxStringBrush", italic: false);
                index = stop;
                continue;
            }

            if (current == '@' && index + 1 < line.Length && IsWordStart(line[index + 1]))
            {
                var end = index + 1;
                while (end < line.Length && IsWordPart(line[end]))
                {
                    end++;
                }

                Add(paragraph, line[index..end], "SyntaxStringBrush", italic: false);
                index = end;
                continue;
            }

            if (IsWordStart(current))
            {
                var end = index + 1;
                while (end < line.Length && IsWordPart(line[end]))
                {
                    end++;
                }

                var word = line[index..end];
                Add(
                    paragraph,
                    word,
                    Keywords.Contains(word) ? "DisassemblyHeaderBrush" : "ForegroundBrush",
                    italic: false);
                index = end;
                continue;
            }

            var plainEnd = index + 1;
            while (plainEnd < line.Length
                && !IsWordStart(line[plainEnd])
                && line[plainEnd] is not ('\'' or '[' or '@' or '-' or '/'))
            {
                plainEnd++;
            }

            Add(paragraph, line[index..plainEnd], "ForegroundBrush", italic: false);
            index = plainEnd;
        }
    }

    private static bool IsWordStart(char value) => char.IsLetter(value) || value == '_';

    private static bool IsWordPart(char value) => char.IsLetterOrDigit(value) || value is '_' or '$' or '#';

    private static void Add(Paragraph paragraph, string text, string brushKey, bool italic)
    {
        var run = new Run(text);
        run.SetResourceReference(TextElement.ForegroundProperty, brushKey);
        if (italic)
        {
            run.FontStyle = FontStyles.Italic;
        }

        paragraph.Inlines.Add(run);
    }
}
