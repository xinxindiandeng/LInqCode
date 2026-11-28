using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace LinqCode.UI.Editor;

/// <summary>
/// "这一块能点"的悬停提示：给一段文字加下划线 + 极淡底色。
/// </summary>
/// <remarks>
/// 【和 <see cref="SpanHighlightColorizer"/> 的分工】那个回答"当前选中/当前实参是哪里"，
/// 用不透明底色（必须一眼看到）；这个回答"鼠标底下这一块可以跳过去"，用下划线（不能盖掉语法着色）。
/// 两者可能落在同一个 token 上（选中了一个 Syntax 节点、又按住 Ctrl 悬停在同一处），所以颜色与形态都必须能区分。
/// <para>
/// 【为什么还是 <see cref="DocumentColorizingTransformer"/>】和背景高亮同一个坑：
/// <see cref="IBackgroundRenderer"/> 在本项目的离屏渲染路径里画了看不见，改文字属性才可靠。
/// 下划线走 <c>SetTextDecorations</c>，属于文字自身的属性，缩放/换行/滚动都不会错位。
/// </para>
/// <para>
/// 【只用一条区间】悬停永远只有一个目标（鼠标只有一个位置），没必要做多区间集合；
/// 保持单段也让"什么时候该重绘"变得可判定——区间没变就不重绘，见 <see cref="Set"/>。
/// </para>
/// </remarks>
public sealed class LinkSpanColorizer : DocumentColorizingTransformer
{
    private readonly TextView _textView;
    private readonly string _underlineKey;
    private readonly string _tintKey;
    private TextSegment? _segment;

    /// <summary>上一次用过的下划线画笔与其装饰（颜色不变就复用，见 <see cref="Decoration"/>）。</summary>
    private Brush? _decorationBrush;
    private TextDecorationCollection? _decorations;

    /// <param name="textView">目标文本视图。</param>
    /// <param name="underlineKey">下划线颜色的主题键。</param>
    /// <param name="tintKey">底色（极淡）的主题键。</param>
    public LinkSpanColorizer(
        TextView textView,
        string underlineKey = "EditorLinkBrush",
        string tintKey = "EditorLinkTintBrush")
    {
        ArgumentNullException.ThrowIfNull(textView);
        _textView = textView;
        _underlineKey = underlineKey;
        _tintKey = tintKey;
        _textView.LineTransformers.Add(this);
    }

    public bool IsActive => _segment is not null;

    /// <summary>下划线覆盖 [start, start+length)；长度为 0 或越界等同于清除。</summary>
    /// <remarks>
    /// 区间没变就直接返回：鼠标在同一个标识符内移动会连续触发十几次，
    /// 每次都 <see cref="TextView.Redraw"/> 会把大文件拖到明显卡顿。
    /// </remarks>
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

        if (_segment is { } current && current.StartOffset == start && current.Length == length)
        {
            return;
        }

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

    /// <remarks>必须 <see cref="TextView.Redraw()"/>：着色作用在已生成的文字行上，只重绘不重建行等于没改。</remarks>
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

        var underline = Resource(_underlineKey) as Brush;
        var tint = Resource(_tintKey) as Brush;
        if (underline is null && tint is null)
        {
            return;
        }

        ChangeLinePart(start, end, element =>
        {
            // 保留语法着色给出的前景色，只补"能点"的两个信号：下划线 + 淡底。
            if (tint is not null)
            {
                element.TextRunProperties.SetBackgroundBrush(tint);
            }

            if (underline is not null)
            {
                element.TextRunProperties.SetTextDecorations(Decoration(underline));
            }
        });
    }

    /// <summary>下划线必须自带画笔：<see cref="TextDecorations.Underline"/> 用的是**文字自身的前景色**。</summary>
    /// <remarks>
    /// 直接给现成的那一份会得到一个"和字母同色"的下划线——在深色主题的语法着色里几乎看不出来
    /// （方法名是棕色、类型名是青蓝，下划线跟着变成一样的颜色就等于没画）。
    /// 自带 <see cref="Pen"/> 之后下划线永远是链接色，与文字颜色解耦。
    /// <para>
    /// 颜色没变就复用上一份（已 Freeze，可跨次共享）：这个方法在每次
    /// <c>ChangeLinePart</c> 回调里都会被调用，滚动/悬停时是高频路径。
    /// </para>
    /// </remarks>
    private TextDecorationCollection Decoration(Brush brush)
    {
        if (_decorations is { } cached && ReferenceEquals(_decorationBrush, brush))
        {
            return cached;
        }

        var pen = new Pen(brush, 1);
        if (pen.CanFreeze)
        {
            pen.Freeze();
        }

        var decorations = new TextDecorationCollection
        {
            new TextDecoration(
                TextDecorationLocation.Underline,
                pen,
                0,
                TextDecorationUnit.Pixel,
                TextDecorationUnit.Pixel),
        };
        if (decorations.CanFreeze)
        {
            decorations.Freeze();
        }

        _decorationBrush = brush;
        _decorations = decorations;
        return decorations;
    }

    private static object? Resource(string key) => Application.Current?.TryFindResource(key);
}
