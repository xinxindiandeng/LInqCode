using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using LinqCode.Core.Text;

namespace LinqCode.UI.Editor;

/// <summary>
/// 缩进参考线：在每级缩进处画一条浅色竖线，滚动时跟随。
/// </summary>
/// <remarks>
/// 列号由两个前端共用的 <see cref="IndentGuideCalculator"/> 算出（tab 展开、纯空白行跳过），
/// 这里只把列号换算成 x 坐标并画线。关掉时整层不画，切换开关只需重绘一次。
/// </remarks>
public sealed class IndentGuideRenderer : IBackgroundRenderer
{
    /// <summary>行首空白最多读这么多字符：再深的缩进已经看不清，也超出 <see cref="IndentGuideCalculator.MaxGuides"/>。</summary>
    private const int IndentScanLimit = 128;

    private readonly TextEditor _editor;
    private readonly TextView _textView;
    private bool _enabled;
    private int _tabSize = 4;

    /// <summary>画笔复用：<see cref="Draw"/> 每次滚动/光标移动都会跑，每帧 new Pen+Brush 纯属浪费。</summary>
    private Pen? _pen;
    private Color _penColor;

    public IndentGuideRenderer(TextEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);
        _editor = editor;
        _textView = editor.TextArea.TextView;
        _textView.BackgroundRenderers.Add(this);
        // 换主题后前景色变了，参考线也得按新色重画。
        _textView.VisualLinesChanged += (_, _) => Invalidate();
    }

    public KnownLayer Layer => KnownLayer.Background;

    public bool IsEnabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
            {
                return;
            }

            _enabled = value;
            Invalidate();
        }
    }

    public int TabSize
    {
        get => _tabSize;
        set
        {
            var size = Math.Clamp(value, 1, 8);
            if (_tabSize == size)
            {
                return;
            }

            _tabSize = size;
            Invalidate();
        }
    }

    public void Invalidate() => _textView.InvalidateVisual();

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!_enabled || textView.Document is not { } document || !textView.VisualLinesValid)
        {
            return;
        }

        var pen = CreatePen();
        var drawnLine = -1;
        Span<int> columns = stackalloc int[IndentGuideCalculator.MaxGuides];
        Span<char> indent = stackalloc char[IndentScanLimit];

        foreach (var visualLine in textView.VisualLines)
        {
            var documentLine = visualLine.FirstDocumentLine;
            if (documentLine.IsDeleted || documentLine.LineNumber == drawnLine)
            {
                continue;
            }

            drawnLine = documentLine.LineNumber;

            // 只扫行首空白：正常行几个字符就停，不必为「这一行有多长」分配一整行字符串。
            var (scanned, hasContent) = ReadIndent(document, documentLine, indent);
            var count = IndentGuideCalculator.ComputeIndent(_tabSize, indent[..scanned], hasContent, columns);
            if (count == 0)
            {
                continue;
            }

            // LineTop / LineBottom 给出的 y 已含滚动量；换行产生的续行只画第一段，避免竖线跨行。
            var top = textView.GetVisualPosition(
                new TextViewPosition(documentLine.LineNumber, 1), VisualYPosition.LineTop).Y;
            var bottom = textView.GetVisualPosition(
                new TextViewPosition(documentLine.LineNumber, 1), VisualYPosition.LineBottom).Y;

            for (var index = 0; index < count; index++)
            {
                var x = textView.GetVisualPosition(
                    new TextViewPosition(documentLine.LineNumber, columns[index]), VisualYPosition.LineTop).X;
                drawingContext.DrawLine(pen, new Point(x, top), new Point(x, bottom));
            }
        }
    }

    /// <summary>把行首空白读进缓冲区；返回读到的字符数与「这一行是否还有内容」。</summary>
    private static (int Length, bool HasContent) ReadIndent(
        ICSharpCode.AvalonEdit.Document.TextDocument document,
        ICSharpCode.AvalonEdit.Document.DocumentLine line,
        Span<char> buffer)
    {
        var length = 0;
        for (var offset = line.Offset; offset < line.EndOffset; offset++)
        {
            var ch = document.GetCharAt(offset);
            if (ch is not (' ' or '\t'))
            {
                return (length, true);
            }

            if (length < buffer.Length)
            {
                buffer[length++] = ch;
            }
        }

        // 整行都是空白（或空行）：不画参考线，否则滚动区会变成一片竖线森林。
        return (length, false);
    }

    /// <summary>
    /// 用编辑器前景色加低透明度调出参考线颜色：深浅主题都自然，不用再配一份主题令牌。
    /// 颜色没变就复用同一个画笔（<see cref="Draw"/> 是逐帧热路径）。
    /// </summary>
    private Pen CreatePen()
    {
        var color = _editor.Foreground is SolidColorBrush solid ? solid.Color : Colors.Gray;
        if (_pen is not null && color == _penColor)
        {
            return _pen;
        }

        var brush = new SolidColorBrush(Color.FromArgb(0x38, color.R, color.G, color.B));
        brush.Freeze();
        var pen = new Pen(brush, 1);
        pen.Freeze();
        _penColor = color;
        _pen = pen;
        return pen;
    }
}
