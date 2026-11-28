using System.Globalization;
using Avalonia.Data.Converters;

namespace LinqCode.Arc.Converters;

/// <summary>
/// 「当前折叠层级是否等于菜单项那一层」→ 菜单勾选态。
/// </summary>
/// <remarks>
/// 六条命令是互斥的（-1 表示全部展开，0-4 表示折到第几层），所以勾选态不是布尔状态，
/// 而是「文档里记的层级 == 这一项代表的层级」。用转换器比在文档模型上挂六个 bool 更省事，
/// 也不会出现「六个里两个同时亮」的中间态。
/// </remarks>
public sealed class NestingLevelMatchConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int level
        && int.TryParse(parameter as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var expected)
        && level == expected;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
