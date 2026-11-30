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
    // 标量：根位置特殊排版、嵌套位置带引号/转义、缩进工具。改写引号规则时这三段要一起看。
    private static void WriteScalar(ScalarNode scalar, StringBuilder builder, bool isRoot)
    {
        if (scalar.IsCircular)
        {
            builder.Append(scalar.Text);
            return;
        }

        if (scalar.IsNull)
        {
            builder.Append("null");
            return;
        }

        if (scalar.IsTruncated && scalar.TruncationNote?.Contains("最大深度", StringComparison.Ordinal) == true)
        {
            builder.Append(scalar.Value is IEnumerable and not string ? "[]" : "{}");
            return;
        }

        if (scalar.Value is JsonDocument or JsonNode or XNode)
        {
            AppendQuoted(builder, scalar.Text);
            return;
        }

        if (scalar.Value is byte[] bytes)
        {
            if (isRoot)
            {
                WriteByteArray(bytes, builder, depth: 0);
            }
            else
            {
                AppendQuoted(builder, FormatByteArray(bytes));
            }

            return;
        }

        if (isRoot)
        {
            builder.Append(FormatRootScalar(scalar));
            return;
        }

        AppendNestedScalar(scalar, builder);
    }

    private static string FormatRootScalar(ScalarNode scalar) => scalar.Value switch
    {
        DateTime dateTime => dateTime.ToString(CultureInfo.CurrentCulture),
        DateTimeOffset offset => offset.ToString(CultureInfo.CurrentCulture),
        DateOnly date => date.ToString(CultureInfo.CurrentCulture),
        TimeOnly time => time.ToString(CultureInfo.CurrentCulture),
        double number when !double.IsFinite(number) => number.ToString(CultureInfo.CurrentCulture),
        float number when !float.IsFinite(number) => number.ToString(CultureInfo.CurrentCulture),
        _ => scalar.Text,
    };

    private static void AppendNestedScalar(ScalarNode scalar, StringBuilder builder)
    {
        switch (scalar.Value)
        {
            case string text:
                AppendQuoted(builder, text);
                return;
            case char character:
                AppendQuoted(builder, character.ToString());
                return;
            case DateTime dateTime:
                AppendQuoted(builder, FormatDateTime(dateTime));
                return;
            case DateTimeOffset offset:
                AppendQuoted(builder, FormatDateTimeOffset(offset));
                return;
            case Guid guid:
                AppendQuoted(builder, guid.ToString("D"));
                return;
            case Uri uri:
                AppendQuoted(builder, uri.ToString());
                return;
            case TimeSpan span:
                AppendQuoted(builder, span.ToString());
                return;
            case DateOnly date:
                AppendQuoted(builder, scalar.Text);
                return;
            case TimeOnly time:
                AppendQuoted(builder, scalar.Text);
                return;
            case double number when !double.IsFinite(number):
                AppendQuoted(builder, scalar.Text);
                return;
            case float number when !float.IsFinite(number):
                AppendQuoted(builder, scalar.Text);
                return;
            case bool flag:
                builder.Append(flag ? "true" : "false");
                return;
            case Enum enumeration:
                builder.Append(Convert.ChangeType(
                    enumeration,
                    Enum.GetUnderlyingType(enumeration.GetType()),
                    CultureInfo.InvariantCulture));
                return;
            default:
                builder.Append(scalar.Text);
                return;
        }
    }

    private static void AppendQuoted(StringBuilder builder, string text)
    {
        builder.Append('"');
        foreach (var character in text)
        {
            switch (character)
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
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                default:
                    if (char.IsControl(character))
                    {
                        builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        builder.Append('"');
    }

    private static void AppendIndent(StringBuilder builder, int depth) =>
        builder.Append(' ', depth * 2);
}
