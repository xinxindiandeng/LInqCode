using System.Globalization;
using Avalonia.Data.Converters;

namespace LinqCode.Arc.Dialogs;

/// <summary>单元格显示：值只做无损文本化，数字与日期固定用 InvariantCulture（AC-LOC-04）。</summary>
public sealed class TableValueConverter : IValueConverter
{
    public static TableValueConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Format(value);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value;

    public static string Format(object? value) => value switch
    {
        null or DBNull => string.Empty,
        byte[] bytes => string.Create(CultureInfo.InvariantCulture, $"<BLOB {bytes.Length} bytes>"),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}