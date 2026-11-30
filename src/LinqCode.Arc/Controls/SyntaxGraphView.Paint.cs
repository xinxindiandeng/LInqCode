using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Controls;

public sealed partial class SyntaxGraphView : Control
{
    // 画笔与文本缓存：Pen 按（颜色,粗细）缓存、FormattedText 按文本缓存，避免每帧重建。
    /// <summary>按（颜色, 线宽）复用的画笔；主题切换时缓存由 <see cref="ActualThemeVariantChanged"/> 清空。</summary>
    private Pen PenFor(IBrush brush, double thickness)
    {
        if (_pens.TryGetValue((brush, thickness), out var cached))
        {
            return cached;
        }

        var pen = new Pen(brush, thickness);
        _pens[(brush, thickness)] = pen;
        return pen;
    }

    /// <summary>标签按文字缓存：拖动与缩放时同一批标签反复画，别每次都重新排版。</summary>
    private FormattedText Label(string text, IBrush foreground)
    {
        if (_labels.TryGetValue(text, out var cached))
        {
            cached.SetForegroundBrush(foreground);
            return cached;
        }

        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            MonoTypeface,
            LabelFontSize,
            foreground);
        _labels[text] = formatted;
        return formatted;
    }

    /// <summary>按真实字体测量标签宽度：方框宽度与文字同源，避免估算偏差挤出省略号。</summary>
    /// <remarks>
    /// 留 24px 余量（左右各 5px 内边距 + 边框 + 四舍五入）：量出来的宽度和真正排版时的宽度
    /// 只要差一两个像素，文字就会折行或被裁掉半个字。
    /// </remarks>
    private double MeasureLabel(string text)
    {
        var formatted = Label(text, Brushes.Black);
        formatted.MaxTextWidth = 10000;
        formatted.Trimming = TextTrimming.None;
        return Math.Clamp(
            formatted.Width + 24,
            SyntaxGraphLayout.MinBoxWidth,
            SyntaxGraphLayout.MaxBoxWidth);
    }
}
