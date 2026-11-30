using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using LinqCode.Abstractions.Inspection;
using LinqCode.UI.Localization;

namespace LinqCode.UI.Results;

public partial class InspectionPanel : UserControl
{
    // 文本解析：IL 偏移、指令与操作数、制表符展开、地址解析。这些同时被建行与同步使用。
    private static string? FormatIlOffset(int? offset) =>
        offset is { } value
            ? string.Create(CultureInfo.InvariantCulture, $"IL_{value:X4}")
            : null;

    /// <summary>把常量操作数尾部的 <c>// 十进制</c> 注释拆出，便于用弱化颜色显示。</summary>
    private static (string Operands, string? Comment) SplitComment(string operand)
    {
        var index = operand.IndexOf("  // ", StringComparison.Ordinal);
        return index < 0
            ? (operand, null)
            : (operand[..index], operand[index..]);
    }

    /// <summary>X64 指令文本为 <c>助记符\t操作数</c>，拆成两列显示。</summary>
    private static (string Mnemonic, string Operands) SplitInstruction(string text)
    {
        var index = text.IndexOf('\t');
        return index < 0
            ? (text, string.Empty)
            : (text[..index], text[(index + 1)..]);
    }

    private static string ExpandTabs(string text)
    {
        if (!text.Contains('\t', StringComparison.Ordinal))
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 16);
        foreach (var character in text)
        {
            if (character == '\t')
            {
                builder.Append(' ', 8 - builder.Length % 8);
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static ulong? ParseAddress(string address) =>
        ulong.TryParse(address, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
