using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace LinqCode.UI.Editor;

/// <summary>编辑器左侧书签边栏：点击切换书签，书签用蓝色小旗标出。</summary>
public sealed class BookmarkMargin : AbstractMargin
{
    private const double MarginWidth = 12;
    private readonly HashSet<int> _lines = new();

    public event EventHandler<int>? LineClicked;

    public BookmarkMargin()
    {
        Cursor = Cursors.Hand;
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

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null)
        {
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        }

        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null)
        {
            newTextView.VisualLinesChanged += OnVisualLinesChanged;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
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

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var textView = TextView;
        if (textView?.Document is null || !textView.VisualLinesValid)
        {
            return;
        }

        var fill = Application.Current?.TryFindResource("AccentBrush") as Brush
            ?? new SolidColorBrush(Color.FromRgb(0x2B, 0x8C, 0xE0));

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
            drawingContext.DrawGeometry(fill, null, CreateRibbon(top));
        }
    }

    /// <summary>小旗形状：矩形加底部一个 V 形缺口，比圆点更容易和断点区分。</summary>
    private static Geometry CreateRibbon(double top)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(2, top), isFilled: true, isClosed: true);
            context.LineTo(new Point(9, top), isStroked: false, isSmoothJoin: false);
            context.LineTo(new Point(9, top + 10), isStroked: false, isSmoothJoin: false);
            context.LineTo(new Point(5.5, top + 7), isStroked: false, isSmoothJoin: false);
            context.LineTo(new Point(2, top + 10), isStroked: false, isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();
}
