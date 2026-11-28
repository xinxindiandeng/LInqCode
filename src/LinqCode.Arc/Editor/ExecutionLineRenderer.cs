using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace LinqCode.Arc.Editor;

/// <summary>
/// 当前调试执行行：整行淡底 + 行首一条实色竖条，滚动时跟随。
/// </summary>
/// <remarks>
/// 只画淡底是不够的——<c>#33</c> 透明度叠在代码背景上几乎看不出来，
/// 真正让人一眼找到「停在哪」的是行首那条竖条（与 VS 的行槽边条同思路）。
/// <para>
/// 坐标取 <see cref="BackgroundGeometryBuilder.GetRectsForSegment"/> 的返回值，
/// 与 <see cref="DiagnosticRenderer"/> 同一套 API：它已经把滚动量算进去，
/// 手写 <c>VisualTop - VerticalOffset</c> 在滚动后会偏移一整段。
/// </para>
/// </remarks>
public sealed class ExecutionLineRenderer : IBackgroundRenderer
{
    private const double BarWidth = 3;

    private static readonly Color FallbackBand = Color.Parse("#40FFD866");
    private static readonly Color FallbackBar = Color.Parse("#FFFFC24F");

    private readonly TextView _textView;
    private int _line;

    public ExecutionLineRenderer(TextView textView)
    {
        ArgumentNullException.ThrowIfNull(textView);
        _textView = textView;
        // 深浅色切换后要按新主题重新取色，否则旧色一直留在屏上。
        _textView.ActualThemeVariantChanged += (_, _) => _textView.InvalidateLayer(KnownLayer.Background);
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
        if (_line <= 0 || !textView.VisualLinesValid || textView.Document is not { } document)
        {
            return;
        }

        if (_line > document.LineCount)
        {
            return;
        }

        var documentLine = document.GetLineByNumber(_line);
        // 空行长度为 0，给 1 是为了让几何构造器仍能返回这一行的矩形。
        var segment = new SimpleSegment(documentLine.Offset, Math.Max(1, documentLine.Length));
        var band = Resource("ExecutionLineBrush", FallbackBand);
        var bar = Resource("ExecutionLineMarkerBrush", FallbackBar);

        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(
                     textView,
                     segment,
                     extendToFullWidthAtLineEnd: true))
        {
            drawingContext.FillRectangle(
                band,
                new Rect(rect.X, rect.Top, textView.Bounds.Width, rect.Height));
            drawingContext.FillRectangle(
                bar,
                new Rect(0, rect.Top, BarWidth, rect.Height));
        }
    }

    /// <summary>按当前主题取画刷；资源缺失时退回内置色，避免主题半成品导致整块不高亮。</summary>
    private IBrush Resource(string key, Color fallback) =>
        Application.Current is { } app
        && app.TryFindResource(key, _textView.ActualThemeVariant, out var resource)
        && resource is IBrush brush
            ? brush
            : new SolidColorBrush(fallback);
}
