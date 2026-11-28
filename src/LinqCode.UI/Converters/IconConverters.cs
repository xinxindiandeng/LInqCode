using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace LinqCode.UI.Converters;

/// <summary>把图标键（如 "folder"）解析成 Icons.xaml 里的 Geometry；找不到时返回空路径。</summary>
public sealed class IconGeometryConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string key && !string.IsNullOrWhiteSpace(key)
            && Application.Current?.TryFindResource("Icon." + key) is Geometry geometry)
        {
            return geometry;
        }

        return Geometry.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>把主题画刷键解析成 Brush；用于按文件类型着色。</summary>
public sealed class IconBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string key && !string.IsNullOrWhiteSpace(key)
            && Application.Current?.TryFindResource(key) is Brush brush)
        {
            return brush;
        }

        return Application.Current?.TryFindResource("MutedForegroundBrush") as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
