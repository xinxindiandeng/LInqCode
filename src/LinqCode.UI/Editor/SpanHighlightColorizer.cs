using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace LinqCode.UI.Editor;

/// <summary>
/// 源码区间的背景高亮：Syntax 页签选中节点时，在编辑器里圈出该节点对应的 span。
/// </summary>
/// <remarks>
/// 【关键取舍】用 <see cref="DocumentColorizingTransformer"/> 改"文字背景"，
/// 而不是用 <see cref="IBackgroundRenderer"/> 画矩形。后者在 <see cref="KnownLayer.Background"/> 上
/// 与文本分层渲染，实测在离屏渲染/首帧场景里画了却看不见（调试时 Draw 被调用、矩形也算出来了，像素仍是纯白）；
/// 前者和文字走同一条渲染管线，一定是可见的，而且高亮范围天然贴合字形（和编辑器自带的搜索高亮一致）。
/// 代价是拿不到"圆角+描边"的效果——这里不需要。
/// </remarks>
public sealed class SpanHighlightColorizer : DocumentColorizingTransformer
{
    private readonly TextView _textView;
    private readonly string _brushKey;
    private TextSegment? _segment;

    /// <param name="textView">目标文本视图。</param>
    /// <param name="brushKey">
    /// 主题里的背景画刷键。不同用途各取一份实例、各用一支画笔：
    /// Syntax 选中是冷蓝（"你点了这个节点"），参数提示是暖黄（"这里要填这一个"），
    /// 同一个 token 上两者可能同时存在，颜色必须能分辨。
    /// </param>
    public SpanHighlightColorizer(TextView textView, string brushKey = "SyntaxSpanHighlightBrush")
    {
        ArgumentNullException.ThrowIfNull(textView);
        _textView = textView;
        _brushKey = brushKey;
        _textView.LineTransformers.Add(this);
    }

    public bool IsActive => _segment is not null;

    /// <summary>高亮 [start, start+length)；长度为 0 或越界时等同于清除。</summary>
    public void Set(int start, int length)
    {
        var document = _textView.Document;
        if (document is null)
        {
            return;
        }

        start = Math.Clamp(start, 0, document.TextLength);
        length = Math.Clamp(length, 0, document.TextLength - start);
        if (length <= 0)
        {
            Clear();
            return;
        }

        // 只做一次性几何查询：编辑发生时由外部清除，靠 TextSegment 自己跟踪变更反而会静默漂移。
        _segment = new TextSegment { StartOffset = start, Length = length };
        Invalidate();
    }

    public void Clear()
    {
        if (_segment is null)
        {
            return;
        }

        _segment = null;
        Invalidate();
    }

    /// <remarks>
    /// 必须 <see cref="TextView.Redraw()"/> 而不是 <c>InvalidateVisual</c>：着色器作用在"已生成的文字行"上，
    /// 只重绘不重建行的话，旧的文字行仍按上次的着色结果渲染，改了等于没改（实测背景色不出现）。
    /// </remarks>
    public void Invalidate() => _textView.Redraw();

    protected override void ColorizeLine(DocumentLine line)
    {
        if (_segment is null)
        {
            return;
        }

        var start = Math.Max(line.Offset, _segment.StartOffset);
        var end = Math.Min(line.EndOffset, _segment.EndOffset);
        if (end <= start)
        {
            return;
        }

        var brush = Resource(_brushKey) as Brush;
        if (brush is null)
        {
            return;
        }

        ChangeLinePart(start, end, element => element.TextRunProperties.SetBackgroundBrush(brush));
    }

    private static object? Resource(string key) => Application.Current?.TryFindResource(key);
}
