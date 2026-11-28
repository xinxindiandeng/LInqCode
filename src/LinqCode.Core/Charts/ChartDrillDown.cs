using System.Globalization;
using System.Text;

namespace LinqCode.Core.Charts;

/// <summary>点击图表数据点时，往编辑器里带的是什么。</summary>
/// <remarks>
/// 默认带分类名而不是数值，是因为数据点最常见的用途是「接着写查询」：
/// <c>Where(x =&gt; x.Month == </c> 后面要的正是那个分类的字符串字面量；
/// 而数值多半只是用来核对，按住 Ctrl 再点才带。
/// </remarks>
public enum ChartInsertKind
{
    /// <summary>分类名，写成 C# 字符串字面量（可直接粘进代码）。</summary>
    Label,

    /// <summary>数值：不带千分位、按不变文化格式化（<c>1,234.5</c> 粘进代码是语法错误）。</summary>
    Value,
}

/// <summary>
/// 图表下钻：把「点了图上的某个点」翻译成「往编辑器里插一段什么」。
/// </summary>
/// <remarks>
/// 【为什么放内核】下钻要回答三个问题：点中了哪个点（<see cref="HitPoint"/>）、
/// 该带分类还是数值（<see cref="InsertText"/>）、文字怎么转义（<see cref="Literal"/>）。
/// 三个答案只要有一端自己实现，就会出现「Arc 点得中、WPF 点不中」「同一份数据一端插
/// <c>"三月"</c>、另一端插 <c>\"三月\"</c>」这类只在某一边出现的问题 —— 与悬浮提示、
/// 图例命中、缩放是同一类坑，所以也放在同一个位置：内核判定，两端只负责搬运坐标。
/// <para>
/// 【下钻与悬浮的区别】悬浮是「看一眼」，用 <see cref="ChartGeometry.HitTest"/> 的 12px 容差找最近的点；
/// 下钻是「拿走它」，除了点还要认饼图的扇形（饼图没有点，只有块）。
/// </para>
/// </remarks>
public static class ChartDrillDown
{
    /// <summary>
    /// 找 (<paramref name="x"/>, <paramref name="y"/>) 下的数据点；没点中返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 先按点找（折线/柱/面积/散点/雷达/漏斗都有 <see cref="ChartLayout.Markers"/>），
    /// 再按扇形找（饼图）：饼图的「数据点」是一整块扇形，只认圆心 12px 的话
    /// 用户点在扇面中间就会毫无反应，像是功能没做。
    /// </remarks>
    public static ChartMarker? HitPoint(ChartLayout? layout, double x, double y)
    {
        if (layout is null)
        {
            return null;
        }

        if (ChartGeometry.HitTest(layout, x, y) is { } marker)
        {
            return marker;
        }

        // 扇形命中合成一个「以点击处为坐标」的 marker：坐标为真的用不上（下钻不画提示），
        // 但保持返回类型统一，调用端不必为饼图写第二条分支。
        return ChartGeometry.HitSlice(layout, x, y) is { } slice
            ? new ChartMarker(slice.SeriesIndex, string.Empty, slice.Label, slice.Value, x, y)
            : null;
    }

    /// <summary>该往编辑器里插的文本：分类名 → 字符串字面量；数值 → 纯数字。</summary>
    /// <remarks>
    /// 分类名为空时退成数值：没有名字的系列（比如散点只喂了 (x, y)）点一下什么都不带，
    /// 用户会以为坏了；带上数值至少能拿去核对。
    /// </remarks>
    public static string InsertText(ChartMarker marker, ChartInsertKind kind)
    {
        ArgumentNullException.ThrowIfNull(marker);

        if (kind == ChartInsertKind.Value || string.IsNullOrEmpty(marker.Label))
        {
            // 数值格式与纵轴刻度、悬浮提示同口径（ChartPainter.FormatValue），
            // 否则图上写 1,234.5、粘到代码里成了两个参数。
            return ChartPainter.FormatValue(marker.Value);
        }

        return Literal(marker.Label);
    }

    /// <summary>把任意文本变成 C# 字符串字面量（含两侧引号）。</summary>
    /// <remarks>
    /// 【为什么不转义汉字】源码是 UTF-8，<c>"\u4e09\u6708"</c> 读起来像乱码；
    /// 只转义会破坏字面量的字符：引号、反斜杠、换行、制表符、其它控制字符。
    /// </remarks>
    public static string Literal(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "\"\"";
        }

        var builder = new StringBuilder(text.Length + 2);
        builder.Append('"');
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\0':
                    builder.Append("\\0");
                    break;
                default:
                    if (char.IsControl(ch))
                    {
                        builder.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(ch);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    /// <summary>状态栏用的一句话：与悬浮提示一字不差（<c>系列 · 分类：数值</c>）。</summary>
    /// <remarks>
    /// 复用 <see cref="ChartPainter.MarkerTooltip"/> 而不是另写一句：
    /// 同一张图上「悬浮看到的名字」和「插入后状态栏写的名字」不一样，用户会怀疑下钻带错了点。
    /// </remarks>
    public static string Describe(ChartMarker marker) => ChartPainter.MarkerTooltip(marker) ?? string.Empty;
}
