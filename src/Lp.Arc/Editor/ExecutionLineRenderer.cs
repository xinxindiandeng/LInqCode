using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.Rendering;

namespace Lp.Arc.Editor;

/// <summary>当前调试执行行：在文字背后铺一条整行底色，滚动时跟随。</summary>
public sealed class ExecutionLineRenderer : IBackgroundRenderer
{
    private readonly TextView _textView;
    private int _line;

    public ExecutionLineRenderer(TextView textView)
    {
        ArgumentNullException.ThrowIfNull(textView);
        _textView = textView;
    }

    public KnownLayer Layer => KnownLayer.Background;

    public void SetLine(int line)
    {
        if (_line == line)
        {
            return;
        }

        _line = line;
        _textView.InvalidateLayer(KnownLayer.Background);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_line <= 0 || !textView.VisualLinesValid)
        {
            return;
        }

        var visualLine = textView.GetVisualLine(_line);
        if (visualLine is null)
        {
            return;
        }

        var brush = Avalonia.Application.Current is { } app
            && app.TryFindResource("ExecutionLineBrush", textView.ActualThemeVariant, out var resource)
            && resource is IBrush found
                ? found
                : new SolidColorBrush(Color.Parse("#33FFD866"));

        var top = visualLine.VisualTop - textView.VerticalOffset;
        drawingContext.FillRectangle(brush, new Rect(0, top, textView.Bounds.Width, visualLine.Height));
    }
}