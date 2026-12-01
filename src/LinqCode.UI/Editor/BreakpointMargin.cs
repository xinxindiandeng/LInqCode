using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace LinqCode.UI.Editor;

/// <summary>编辑器左侧断点边栏：点击切换断点，实心/空心圆点区分已验证状态。</summary>
public sealed class BreakpointMargin : AbstractMargin
{
    private const double MarginWidth = 16;
    private readonly HashSet<int> _lines = new();
    private readonly HashSet<int> _verified = new();
    private readonly HashSet<int> _disabled = new();

    /// <summary>空心圆圈的笔：冻结后可跨次共享，也省掉每帧的冻结检查。</summary>
    private static readonly Pen OutlinePen = CreateOutlinePen();

    public event EventHandler<int>? LineClicked;

    public BreakpointMargin()
    {
        Cursor = Cursors.Hand;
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

        var fill = Application.Current?.TryFindResource("BreakpointBrush") as Brush
            ?? new SolidColorBrush(Color.FromRgb(0xE5, 0x14, 0x00));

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

            var center = new Point(MarginWidth / 2, visualLine.VisualTop - textView.VerticalOffset + (visualLine.Height / 2));
            if (_disabled.Contains(lineNumber))
            {
                // 禁用断点：灰色空心圈（降透明度），与未验证的红色空心圈区分。
                drawingContext.PushOpacity(0.4);
                drawingContext.DrawEllipse(null, OutlinePen, center, 4, 4);
                drawingContext.Pop();
            }
            else if (_verified.Contains(lineNumber))
            {
                drawingContext.DrawEllipse(fill, null, center, 4.5, 4.5);
            }
            else
            {
                drawingContext.DrawEllipse(null, OutlinePen, center, 4, 4);
            }
        }
    }

    private static Pen CreateOutlinePen()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0xC5, 0x2B, 0x2C));
        brush.Freeze();
        var pen = new Pen(brush, 1.2);
        pen.Freeze();
        return pen;
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();
}
