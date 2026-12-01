using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit.Editing;

namespace LinqCode.Arc.Editor;

/// <summary>编辑器左侧断点边栏：点击切换断点，实心/空心圆点区分是否已验证。</summary>
public sealed class BreakpointMargin : AbstractMargin
{
    private const double MarginWidth = 16;
    private readonly HashSet<int> _lines = new();
    private readonly HashSet<int> _verified = new();
    private readonly HashSet<int> _disabled = new();

    // 空心圆（未验证断点）的描边要跟着主题换色，不能把浅色主题的红色写死在构造期。
    private Pen? _outlinePen;
    private ThemeVariant? _outlinePenVariant;

    public event EventHandler<int>? LineClicked;

    public BreakpointMargin()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        Width = MarginWidth;
    }

    public void SetBreakpoints(IEnumerable<int> lines, IEnumerable<int>? verified = null, IEnumerable<int>? disabled = null)
    {
        _lines.Clear();
        foreach (var line in lines)
        {
            _lines.Add(line);
        }

        _verified.Clear();
        if (verified is not null)
        {
            foreach (var line in verified)
            {
                _verified.Add(line);
            }
        }

        _disabled.Clear();
        if (disabled is not null)
        {
            foreach (var line in disabled)
            {
                _lines.Add(line);
                _disabled.Add(line);
            }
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

        var fill = Avalonia.Application.Current is { } app
            && app.TryFindResource("BreakpointBrush", ActualThemeVariant, out var resource)
            && resource is IBrush brush
                ? brush
                : new SolidColorBrush(Color.Parse("#E51400"));

        if (_outlinePen is null || _outlinePenVariant != ActualThemeVariant)
        {
            _outlinePen = new Pen(fill, 1.2);
            _outlinePenVariant = ActualThemeVariant;
        }

        var outlinePen = _outlinePen;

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

            var center = new Point(
                MarginWidth / 2,
                visualLine.VisualTop - textView.VerticalOffset + (visualLine.Height / 2));
            if (_disabled.Contains(lineNumber))
            {
                // 禁用断点：半透明空心圈，与未验证的实红空心圈区分。
                using (context.PushOpacity(0.4))
                {
                    context.DrawEllipse(null, outlinePen, center, 4, 4);
                }
            }
            else if (_verified.Contains(lineNumber))
            {
                context.DrawEllipse(fill, null, center, 4.5, 4.5);
            }
            else
            {
                context.DrawEllipse(null, outlinePen, center, 4, 4);
            }
        }
    }
}