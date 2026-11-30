using System.Globalization;
using System.Text;

namespace LINQPad.Controls;

// JSON 转义：给「把参数递进浏览器」那条路准备的最小实现（本批只用来保持 API 形状）。
public partial class Control
{
    /// <summary>把字符串转义成 JSON 字符串字面量。</summary>
    public static string JsonEncode(string s)
    {
        ArgumentNullException.ThrowIfNull(s);

        var builder = new StringBuilder(s.Length + 2);
        builder.Append('"');
        foreach (var c in s)
        {
            switch (c)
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
                default:
                    if (c < ' ')
                    {
                        builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        builder.Append('"');
        return builder.ToString();
    }

    /// <summary>把插值字符串里的每个参数先 JSON 转义再填回占位符。</summary>
    /// <remarks>参考实现用它把参数安全地递进 JS；本批没有 JS 调用，保留它是为了脚本能编译。</remarks>
    public static string JsonEncodeArgs(FormattableString stringWithJsonArgs)
    {
        ArgumentNullException.ThrowIfNull(stringWithJsonArgs);

        var encoded = stringWithJsonArgs.GetArguments()
            .Select(argument => JsonEncode(argument?.ToString() ?? "null"))
            .ToArray();
        return string.Format(CultureInfo.InvariantCulture, stringWithJsonArgs.Format, encoded);
    }
}
