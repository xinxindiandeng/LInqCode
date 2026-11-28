using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace LinqCode.Arc.Controls;

/// <summary>
/// 表达式树只读视图：引导线弱化、节点种类着色、标记与字符串用高亮色（与 WPF 版 <c>SyntaxTextView</c> 同一条规则）。
/// </summary>
/// <remarks>
/// 表达式文本是「树形缩进 + 两空格分隔的种类/明细」的纯文本，服务层只给出字符串；
/// 这里按行切段重建 <see cref="InlineCollection"/>，不引入语法解析器。
/// 主题切换时必须整表重建：刷子是按资源键取的，颜色不会随 <c>Run</c> 自动更新。
/// </remarks>
public sealed class ExpressionTreeView : SelectableTextBlock
{
    private const double LinePixelHeight = 18;

    public ExpressionTreeView()
    {
        LineHeight = LinePixelHeight;
        TextWrapping = TextWrapping.NoWrap;
        ActualThemeVariantChanged += (_, _) => Render();
        AttachedToVisualTree += (_, _) => Render();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            Render();
        }
    }

    private void Render()
    {
        var inlines = new InlineCollection();
        var text = Text ?? string.Empty;
        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0)
            {
                inlines.Add(new LineBreak());
            }

            AppendLine(inlines, lines[index].TrimEnd('\r'));
        }

        Inlines = inlines;
    }

    private void AppendLine(InlineCollection inlines, string line)
    {
        if (line.Length == 0)
        {
            inlines.Add(new Run(" "));
            return;
        }

        var guideEnd = 0;
        while (guideEnd < line.Length && IsGuide(line[guideEnd]))
        {
            guideEnd++;
        }

        if (guideEnd > 0)
        {
            AddRun(inlines, line[..guideEnd], "MutedForegroundBrush");
        }

        var rest = line[guideEnd..];
        var separator = rest.IndexOf("  ", StringComparison.Ordinal);
        var kind = separator >= 0 ? rest[..separator] : rest;
        var detail = separator >= 0 ? rest[(separator + 2)..] : string.Empty;

        if (kind.Length > 0)
        {
            AddRun(inlines, kind, "DisassemblyHeaderBrush");
        }

        if (detail.Length == 0)
        {
            return;
        }

        if (separator >= 0)
        {
            inlines.Add(new Run("  "));
        }

        var brush = detail.StartsWith('"') || detail.StartsWith('\'')
            ? "SyntaxStringBrush"
            : kind.EndsWith("Token", StringComparison.Ordinal)
                ? "SyntaxTokenBrush"
                : "ForegroundBrush";
        AddRun(inlines, detail, brush);
    }

    private static bool IsGuide(char value) => value is '│' or '├' or '└' or '─' or ' ';

    private void AddRun(InlineCollection inlines, string text, string brushKey) =>
        inlines.Add(new Run(text) { Foreground = Resolve(brushKey) });

    private IBrush? Resolve(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : null;
}