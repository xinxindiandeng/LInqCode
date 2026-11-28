using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit.Editing;

namespace LinqCode.Arc.Editor;

/// <summary>编辑器左侧书签边栏：点击切换书签，书签用主题强调色的小旗标出。</summary>
public sealed class BookmarkMargin : AbstractMargin
{
    private const double MarginWidth = 12;
    private readonly HashSet<int> _lines = new();

    // 主题切换时强调色会变：缓存的画刷必须跟 ActualThemeVariant 一起失效。
    private IBrush? _fill;
    private ThemeVariant? _fillVariant;

    public event EventHandler<int>? LineClicked;

    public BookmarkMargin()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        Width = MarginWidth;
    }

    public void SetLines(IEnumerable<int> lines)
    {
        _lines.Clear();
        foreach (var line in lines)
        {
            _lines.Add(line);
        }

        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var textView = TextView;
        if (textView?.Document is null)
        {
            return;
        }

        var line = textView.GetVisualLineFromVisualTop(e.GetPosition(this).Y + textView.VerticalOffset);
        if (line is not null)
        {
            LineClicked?.Invoke(this, line.FirstDocumentLine.LineNumber);
        }

        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);

        var textView = TextView;
        if (textView?.Document is null || !textView.VisualLinesValid)
        {
            return;
        }

        if (_fill is null || _fillVariant != ActualThemeVariant)
        {
            _fill = Avalonia.Application.Current is { } app
                && app.TryFindResource("AccentBrush", ActualThemeVariant, out var resource)
                && resource is IBrush brush
                    ? brush
                    : new SolidColorBrush(Color.Parse("#2B8CE0"));
            _fillVariant = ActualThemeVariant;
        }

        var fill = _fill;
        foreach (var lineNumber in _lines)
        {
            if (lineNumber < 1 || lineNumber > textView.Document.LineCount)
            {
                continue;
            }

            var visualLine = textView.GetVisualLine(lineNumber);
            if (visualLine is null)
            {
                continue;
            }

            var top = visualLine.VisualTop - textView.VerticalOffset + (visualLine.Height - 10) / 2;
            context.DrawGeometry(fill, null, CreateRibbon(top));
        }
    }

    /// <summary>小旗形状：矩形加底部一个 V 形缺口，比圆点更容易和断点区分。</summary>
    private static Geometry CreateRibbon(double top)
    {
        var geometry = new StreamGeometry();
        using (var stream = geometry.Open())
        {
            stream.BeginFigure(new Point(2, top), isFilled: true);
            stream.LineTo(new Point(9, top));
            stream.LineTo(new Point(9, top + 10));
            stream.LineTo(new Point(5.5, top + 7));
            stream.LineTo(new Point(2, top + 10));
            stream.EndFigure(isClosed: true);
        }

        return geometry;
    }
}
