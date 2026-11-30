using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

public sealed partial class TextResultsFormatter : IResultsFormatter
{
    // 值类型格式化：日期、带偏移的日期、TimeSpan 分数秒。
    private static string FormatDateTime(DateTime value)
    {
        var text = value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        text += FormatFraction(value.Ticks % TimeSpan.TicksPerSecond);
        return value.Kind switch
        {
            DateTimeKind.Utc => text + "Z",
            DateTimeKind.Local => text + value.ToString("zzz", CultureInfo.InvariantCulture),
            _ => text,
        };
    }

    private static string FormatDateTimeOffset(DateTimeOffset value)
    {
        var text = value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        return text + FormatFraction(value.Ticks % TimeSpan.TicksPerSecond)
            + value.ToString("zzz", CultureInfo.InvariantCulture);
    }

    private static string FormatFraction(long ticks)
    {
        if (ticks == 0)
        {
            return string.Empty;
        }

        Span<char> digits = stackalloc char[7];
        ticks.TryFormat(digits, out _, "D7", CultureInfo.InvariantCulture);
        return "." + digits.TrimEnd('0').ToString();
    }
}
