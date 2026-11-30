using System.Globalization;

namespace LinqCode.Arc.Services.Output;

// 把宿主/反编译器吐出的文本拆成列：IL 常量注释、助记符/操作数、绝对地址转 L 偏移。
// 全部是纯静态函数，与模型状态无关。
public sealed partial class InspectionModel
{
    /// <summary>IL 常量操作数常带 <c>// 十进制</c>，拆出来用弱化颜色显示。</summary>
    private static (string Operand, string Comment) SplitComment(string operand)
    {
        var index = operand.IndexOf("  // ", StringComparison.Ordinal);
        return index < 0
            ? (operand, string.Empty)
            : (operand[..index], operand[index..]);
    }

    /// <summary>宿主输出 <c>助记符\t操作数</c>；测试替身可能只给 <c>mov rax, rcx</c>。</summary>
    private static (string Mnemonic, string Operand) SplitInstruction(string text)
    {
        var separator = text.IndexOf('\t');
        if (separator < 0)
        {
            separator = text.IndexOf(' ');
        }

        return separator < 0
            ? (text, string.Empty)
            : (text[..separator], text[(separator + 1)..]);
    }

    private static string RelativeAddress(string address, ulong? origin)
    {
        if (origin is not { } start || ParseAddress(address) is not { } current || current < start)
        {
            return address;
        }

        return string.Create(CultureInfo.InvariantCulture, $"L{current - start:x4}");
    }

    private static ulong? ParseAddress(string? address) =>
        ulong.TryParse(address, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
