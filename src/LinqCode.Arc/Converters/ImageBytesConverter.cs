using System.Diagnostics;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace LinqCode.Arc.Converters;

/// <summary>
/// 图片结果块的字节 → <see cref="Bitmap"/>，供结果区模板显示。
/// </summary>
/// <remarks>
/// 解码放在界面层：服务层的 <c>ImageResult</c> 只带原始字节（那一层不引用 Avalonia）。
/// 解不出来返回 null —— 一张坏图不该让整块结果消失，更不该把界面炸掉。
/// <para>
/// ponytail: 每次绑定都新建一张位图（没有缓存）。结果区的图片是逐块显示的，
/// 数量级在个位数；真出现「几百张图」的脚本再补按字节哈希的缓存。
/// </para>
/// </remarks>
public sealed class ImageBytesConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not byte[] { Length: > 0 } data)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(data, writable: false);
            return new Bitmap(stream);
        }
        catch (Exception ex)
        {
            // 坏图只让它自己不显示，不连累整块结果；原因留给调试输出。
            Debug.WriteLine($"图片结果解码失败：{ex}");
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
