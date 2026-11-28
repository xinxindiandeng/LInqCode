using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LinqCode.Core.Layout;

namespace LinqCode.UI.Converters;

/// <summary>非空 → Visible；为空 → Collapsed。Invert 为 true 时反向。</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value is not null;
        if (Invert)
        {
            visible = !visible;
        }

        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>true → 参数指定的 GridLength（"*" 或像素数），false → 0；用于收起调试面板板块。</summary>
public sealed class BooleanToGridLengthConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true)
        {
            return new GridLength(0);
        }

        if (parameter is not string text || text == "*")
        {
            return new GridLength(1, GridUnitType.Star);
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var pixels)
            ? new GridLength(pixels)
            : new GridLength(1, GridUnitType.Star);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// 结果区全屏开关 → 行高。参数是「正常时的高度」：<c>Auto</c> 或 <c>*</c>；全屏一律压成 0。
/// <para>全屏下还要把行的 <c>MinHeight</c> 一起归零，否则编辑器那行被 MinHeight 撑住，压不下去。</para>
/// </summary>
public sealed class FullScreenRowHeightConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is false)
        {
            return new GridLength(0);
        }

        return parameter is "*" ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>bool → 参数指定的像素值（false 时为 0）：全屏时把 <c>MinHeight</c> 一起收掉。</summary>
public sealed class BooleanToPixelsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not true)
        {
            return 0d;
        }

        return parameter is string text
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var pixels)
                ? pixels
                : 0d;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// 分屏布局 → 结果宿主某一行/列的尺寸。参数写成 <c>"Row:0"</c> / <c>"Col:2"</c>。
/// </summary>
/// <remarks>
/// 【为什么要三行三列】一块固定的 3×3 网格装得下「单面板 / 左右 / 上下」三种排布：
/// 左右分屏用列、上下分屏用行，另一轴退化成 1 个星号格。这样切换方向时不需要重建
/// 行/列集合（WPF 里重建会连带丢掉用户拖出来的尺寸），只改尺寸与元素位置即可。
/// </remarks>
public sealed class ResultsSplitLengthConverter : IValueConverter
{
    private static readonly GridLength Star = new(1, GridUnitType.Star);
    private static readonly GridLength Splitter = new(5);
    private static readonly GridLength Zero = new(0);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var layout = value is ResultsPaneLayout known ? known : ResultsPaneLayout.Single;
        var (isRow, slot) = Parse(parameter, "Row");

        var split = isRow
            ? layout == ResultsPaneLayout.SplitHorizontal
            : layout == ResultsPaneLayout.SplitVertical;

        if (!split)
        {
            return slot == 0 ? Star : Zero;
        }

        return slot switch
        {
            0 => Star,
            1 => Splitter,
            _ => Star,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    internal static (bool IsRow, int Slot) Parse(object? parameter, string rowKey)
    {
        var text = parameter as string ?? string.Empty;
        var parts = text.Split(':', 2);
        var isRow = parts[0].Equals(rowKey, StringComparison.OrdinalIgnoreCase);
        var slot = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : 0;
        return (isRow, slot);
    }
}

/// <summary>
/// 分屏布局 → 结果宿主里某块控件的行/列下标。参数写成 <c>"Row:Secondary"</c> / <c>"Col:Splitter"</c>。
/// </summary>
public sealed class ResultsSplitIndexConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var layout = value is ResultsPaneLayout known ? known : ResultsPaneLayout.Single;
        var text = parameter as string ?? string.Empty;
        var parts = text.Split(':', 2);
        var isRow = parts[0].Equals("Row", StringComparison.OrdinalIgnoreCase);
        var role = parts.Length > 1 ? parts[1] : "Primary";

        if (role.Equals("Primary", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var split = isRow
            ? layout == ResultsPaneLayout.SplitHorizontal
            : layout == ResultsPaneLayout.SplitVertical;

        if (!split)
        {
            return 0;
        }

        return role.Equals("Splitter", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>分屏布局 → 分隔条的拖动方向：水平分屏拖行高、垂直分屏拖列宽。</summary>
public sealed class ResultsSplitResizeDirectionConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            ResultsPaneLayout.SplitHorizontal => GridResizeDirection.Rows,
            ResultsPaneLayout.SplitVertical => GridResizeDirection.Columns,
            _ => GridResizeDirection.Auto,
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// 结果行高：<c>[IsResultsPanelShown, IsResultsFullScreen]</c> → 行高。
/// 隐藏 → 0；全屏 → 1 星（吃满剩下的空间）；正常 → 0.45 星。
/// </summary>
public sealed class ResultsRowHeightConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not true)
        {
            return new GridLength(0);
        }

        return values[1] is true
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(0.45, GridUnitType.Star);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
