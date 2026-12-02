using System.Text;

namespace LinqCode.Abstractions.Results;

/// <summary>
/// RFC 4180 字段转义。之前 Arc / WPF / CLI 各写一份（三处细节已开始分叉），
/// 统一到这里后改边界规则只需改一处（架构审计 R2）。
/// </summary>
public static class Csv
{
    /// <summary>直接追加一个已转义字段（不含逗号分隔符）。</summary>
    public static void AppendField(StringBuilder builder, string? value)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        // 只有含分隔符、引号或换行才需要加引号；否则原样写出，避免导出的文件全是引号。
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            builder.Append(value);
            return;
        }

        builder.Append('"');
        foreach (var character in value)
        {
            if (character == '"')
            {
                builder.Append('"');
            }

            builder.Append(character);
        }

        builder.Append('"');
    }

    /// <summary>TSV 字段转义：单元格里的制表符/换行换成空格，避免一列被拆成两列。</summary>
    public static void AppendTsvField(StringBuilder builder, string? value)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        if (value.AsSpan().IndexOfAny('\t', '\r', '\n') < 0)
        {
            builder.Append(value);
            return;
        }

        foreach (var character in value)
        {
            builder.Append(character is '\t' or '\r' or '\n' ? ' ' : character);
        }
    }

    /// <summary>返回一个已转义字段；需要自己拼分隔符时用这个。</summary>
    public static string Field(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
