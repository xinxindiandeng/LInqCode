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
    // 集合与对象：列表/对象的递归下行，字节数组单独走 hex dump 形态。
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
}
