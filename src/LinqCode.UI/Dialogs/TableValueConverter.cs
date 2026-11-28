using System.Globalization;
using System.Windows.Data;

namespace LinqCode.UI.Dialogs;

/// <summary>表数据单元格：数据库里的原始值按 InvariantCulture 显示，空值显示为空串。</summary>
public sealed class TableValueConverter : IValueConverter
{
    public static TableValueConverter Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        null or DBNull => string.Empty,
        byte[] bytes => string.Create(CultureInfo.InvariantCulture, $"<BLOB {bytes.Length} bytes>"),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value;
}