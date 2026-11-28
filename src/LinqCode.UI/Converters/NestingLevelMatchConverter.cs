using System.Globalization;
using System.Windows.Data;

namespace LinqCode.UI.Converters;

/// <summary>
/// 「当前折叠层级是否等于菜单项那一层」→ 勾选态（与 Arc 端同名转换器同一语义）。
/// </summary>
/// <remarks>
/// 六条命令互斥（-1 = 全部展开，0-4 = 折到第几层），勾选态不是布尔开关而是相等比较。
/// WPF 的 <c>MenuBarItem.IsCheckable</c> 点击时会自己翻一次本地值，所以处理器里要显式把
/// 被点中的那一项重新置真，否则「点已经勾着的那一项」会留下一个假空勾。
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
