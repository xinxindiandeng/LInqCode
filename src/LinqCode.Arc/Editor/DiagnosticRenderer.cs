using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using LinqCode.Abstractions.Execution;

namespace LinqCode.Arc.Editor;

/// <summary>把语义诊断画成文字下方的波浪线；滚动时随视觉行重画。</summary>
/// <remarks>
/// 只画线，不负责消息：消息由语义编辑器回填到状态栏（见 <see cref="SemanticEditor"/>）。
/// 悬停气泡留到需要时再做——现在的信息量还不值得为它引入一只新的浮层。
/// </remarks>
public sealed class DiagnosticRenderer : IBackgroundRenderer
{
    private readonly TextView _textView;
    private readonly List<DiagnosticInfo> _diagnostics = [];

    /// <summary>按严重度缓存画笔：Draw 每帧对每条诊断都要用，查主题字典 + new Pen 是纯浪费。</summary>
    private readonly Dictionary<DiagnosticSeverity, IPen> _pens = [];

    public DiagnosticRenderer(TextView textView)
    {
        ArgumentNullException.ThrowIfNull(textView);
        _textView = textView;
        // 深浅色切换后画线颜色要重取；不重画的话旧色会一直留在屏上。
        _textView.ActualThemeVariantChanged += (_, _) =>
        {
            _pens.Clear();
            _textView.InvalidateLayer(KnownLayer.Background);
        };
    }

    public KnownLayer Layer => KnownLayer.Background;

    /// <summary>当前诊断（顺序即语义服务给出的顺序），光标命中测试也读它。</summary>
    public IReadOnlyList<DiagnosticInfo> Diagnostics => _diagnostics;

    public void Set(IReadOnlyList<DiagnosticInfo> diagnostics)
    {
        _diagnostics.Clear();
        _diagnostics.AddRange(diagnostics);
        _textView.InvalidateLayer(KnownLayer.Background);
    }

    public void Clear() => Set([]);

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_diagnostics.Count == 0 || !textView.VisualLinesValid || textView.Document is not { } document)
        {
            return;
        }

        foreach (var diagnostic in _diagnostics)
        {
            var start = OffsetOf(document, diagnostic.StartLine, diagnostic.StartColumn);
            if (start < 0 || start >= document.TextLength)
            {
                continue;
            }

            var end = OffsetOf(document, diagnostic.EndLine, diagnostic.EndColumn);
            var length = end > start ? end - start : 1;
            length = Math.Min(length, document.TextLength - start);

            var pen = PenFor(diagnostic.Severity);
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(
                         textView,
                         new SimpleSegment(start, Math.Max(1, length)),
                         false))
            {
                DrawSquiggle(drawingContext, pen, rect);
            }
        }
    }

    /// <summary>锯齿线：每 2 像素上下交替一格，比直线更容易和文本下划线区分开。</summary>
    private static void DrawSquiggle(DrawingContext context, IPen pen, Rect rect)
    {
        var bottom = rect.Bottom - 1;
        for (var x = rect.Left; x < rect.Right - 1; x += 2)
        {
            var y = ((int)(x - rect.Left) / 2) % 2 == 0 ? bottom - 1 : bottom;
            context.DrawLine(pen, new Point(x, y), new Point(x + 2, y == bottom ? bottom - 1 : bottom));
        }
    }

    private IPen PenFor(DiagnosticSeverity severity)
    {
        if (_pens.TryGetValue(severity, out var cached))
        {
            return cached;
        }

        var pen = new Pen(BrushFor(severity), 1);
        _pens[severity] = pen;
        return pen;
    }

    private IBrush BrushFor(DiagnosticSeverity severity)
    {
        var key = severity switch
        {
            DiagnosticSeverity.Error => "ErrorBrush",
            DiagnosticSeverity.Warning => "WarningBrush",
            _ => "MutedForegroundBrush",
        };

        return Application.Current is { } app
            && app.TryFindResource(key, _textView.ActualThemeVariant, out var resource)
            && resource is IBrush brush
                ? brush
                : Brushes.Gray;
    }

    private static int OffsetOf(TextDocument document, int line, int column)
    {
        if (document.LineCount == 0)
        {
            return -1;
        }

        var target = document.GetLineByNumber(Math.Clamp(line, 1, document.LineCount));
        return target.Offset + Math.Clamp(column - 1, 0, target.Length);
    }
}
