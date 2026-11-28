using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LinqCode.Abstractions.Results;
using LinqCode.Core.Results;

namespace LinqCode.Runtime.Results;

/// <summary>纯文本降级格式。WebView2 不可用时使用。</summary>
public sealed class TextResultsFormatter : IResultsFormatter
{
    public string Format(ObjectNode node, FormatOptions options)
    {
        ArgumentNullException.ThrowIfNull(node);
        var builder = new StringBuilder();
        Write(node, options, builder, depth: 0, isRoot: true);
        return builder.ToString();
    }

    private static void Write(ObjectNode node, FormatOptions options, StringBuilder builder, int depth, bool isRoot)
    {
        if (depth > options.MaxDepth)
        {
            builder.Append('…');
            return;
        }

        switch (node)
        {
            case ScalarNode scalar:
                WriteScalar(scalar, builder, isRoot);
                return;
            case ListNode list:
                WriteList(list, options, builder, depth);
                return;
            case ObjectNode obj:
                WriteObject(obj, options, builder, depth);
                return;
        }
    }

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

    private static void WriteList(ListNode list, FormatOptions options, StringBuilder builder, int depth)
    {
        if (list.Items.Count == 0 && !list.IsTruncated)
        {
            builder.Append("[]");
            return;
        }

        builder.Append('[');
        for (var index = 0; index < list.Items.Count; index++)
        {
            builder.AppendLine();
            AppendIndent(builder, depth + 1);
            Write(list.Items[index], options, builder, depth + 1, isRoot: false);
            if (index < list.Items.Count - 1 || list.IsTruncated)
            {
                builder.Append(',');
            }
        }

        if (list.IsTruncated)
        {
            builder.AppendLine();
            AppendIndent(builder, depth + 1);
            builder.Append(list.TruncationNote);
        }

        builder.AppendLine();
        AppendIndent(builder, depth);
        builder.Append(']');
    }

    private static void WriteObject(ObjectNode obj, FormatOptions options, StringBuilder builder, int depth)
    {
        if (obj.Members.Count == 0 && !obj.IsTruncated)
        {
            builder.Append("{}");
            return;
        }

        builder.Append('{');
        for (var index = 0; index < obj.Members.Count; index++)
        {
            var member = obj.Members[index];
            builder.AppendLine();
            AppendIndent(builder, depth + 1);
            AppendQuoted(builder, member.MemberName ?? string.Empty);
            builder.Append(": ");
            Write(member, options, builder, depth + 1, isRoot: false);
            if (index < obj.Members.Count - 1 || obj.IsTruncated)
            {
                builder.Append(',');
            }
        }

        if (obj.IsTruncated)
        {
            builder.AppendLine();
            AppendIndent(builder, depth + 1);
            builder.Append(obj.TruncationNote);
        }

        builder.AppendLine();
        AppendIndent(builder, depth);
        builder.Append('}');
    }

    private static void WriteByteArray(byte[] bytes, StringBuilder builder, int depth)
    {
        if (bytes.Length == 0)
        {
            builder.Append("[]");
            return;
        }

        builder.Append('[');
        for (var index = 0; index < bytes.Length; index++)
        {
            builder.AppendLine();
            AppendIndent(builder, depth + 1);
            builder.Append(bytes[index].ToString(CultureInfo.InvariantCulture));
            if (index < bytes.Length - 1)
            {
                builder.Append(',');
            }
        }

        builder.AppendLine();
        AppendIndent(builder, depth);
        builder.Append(']');
    }

    private static string FormatByteArray(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return "byte[0]";
        }

        var builder = new StringBuilder(bytes.Length * 3 + 2);
        builder.Append("0x");
        foreach (var value in bytes)
        {
            builder.Append(' ').Append(value.ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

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
