using System.Globalization;
using Iced.Intel;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.Host.Inspection;

internal static partial class NativeInspector
{
// Iced 侧：解码主循环 + 终止/填充判据 + 格式化选项 + 符号解析器（方法内地址出 L 标签，跨方法出符号名）。
    private static IReadOnlyList<NativeInstruction> Decode(ulong address, byte[] code, SymbolMap symbols, bool exact)
    {
        var reader = new ByteArrayCodeReader(code);
        var decoder = Decoder.Create(64, reader);
        decoder.IP = address;
        var resolver = new AddressResolver(address, code.Length, symbols);
        var formatter = CreateFormatter(resolver);
        var mnemonic = new StringOutput();
        var operands = new StringOutput();
        var instructions = new List<NativeInstruction>();

        while (reader.CanReadByte && instructions.Count < MaxInstructions)
        {
            if (!exact && IsPadding(code, (int)(decoder.IP - address), address))
            {
                break;
            }

            var instruction = decoder.Decode();
            if (instruction.Code == Code.INVALID)
            {
                break;
            }

            formatter.FormatMnemonic(instruction, mnemonic);
            formatter.FormatAllOperands(instruction, operands);
            var opcode = mnemonic.ToStringAndReset();
            var text = operands.ToStringAndReset();
            instructions.Add(new NativeInstruction(
                instruction.IP.ToString("X16", CultureInfo.InvariantCulture),
                text.Length == 0 ? opcode : opcode + "\t" + text,
                -1));

            if (!exact && IsTerminal(instruction) && !resolver.IsReferenced(decoder.IP))
            {
                var end = (int)(decoder.IP - address);
                if (end >= code.Length || IsPadding(code, end, address) || symbols.IsMethodStart(decoder.IP))
                {
                    break;
                }
            }
        }

        return instructions;
    }

    private static bool IsTerminal(in Instruction instruction) => instruction.Mnemonic is
        Mnemonic.Ret or Mnemonic.Retf or Mnemonic.Jmp or Mnemonic.Int3 or Mnemonic.Ud2 or Mnemonic.Hlt;

    private static bool IsPadding(byte[] code, int offset, ulong origin)
    {
        if (offset < 0 || offset >= code.Length || code[offset] is not (0xCC or 0x00))
        {
            return false;
        }

        var value = code[offset];
        var absolute = origin + (ulong)offset;
        var alignedEnd = (absolute + 15) & ~15UL;
        var end = (int)Math.Min(code.Length, (long)(alignedEnd - origin));
        if (end <= offset)
        {
            return false;
        }

        for (var index = offset; index < end; index++)
        {
            if (code[index] != value)
            {
                return false;
            }
        }

        return true;
    }

    private static IntelFormatter CreateFormatter(ISymbolResolver resolver)
    {
        var formatter = new IntelFormatter(resolver, null);
        formatter.Options.HexPrefix = "0x";
        formatter.Options.HexSuffix = string.Empty;
        formatter.Options.UppercaseHex = false;
        formatter.Options.LeadingZeros = false;
        formatter.Options.BranchLeadingZeros = true;
        formatter.Options.SpaceAfterOperandSeparator = true;
        formatter.Options.RipRelativeAddresses = false;
        formatter.Options.ShowBranchSize = true;
        formatter.Options.UsePseudoOps = true;
        formatter.Options.MemorySizeOptions = MemorySizeOptions.Default;
        formatter.Options.NumberBase = NumberBase.Hexadecimal;
        return formatter;
    }

    /// <summary>方法内地址输出为 L 标签；跨方法的调用/函数指针替换为本机符号名。</summary>
    private sealed class AddressResolver : ISymbolResolver
    {
        private readonly ulong _origin;
        private readonly int _length;
        private readonly SymbolMap _symbols;
        private readonly HashSet<ulong> _referenced = [];

        public AddressResolver(ulong origin, int length, SymbolMap symbols)
        {
            _origin = origin;
            _length = length;
            _symbols = symbols;
        }

        public bool IsReferenced(ulong address) =>
            address >= _origin && address < _origin + (ulong)_length && _referenced.Contains(address);

        public bool TryGetSymbol(
            in Instruction instruction,
            int operand,
            int instructionOperand,
            ulong address,
            int addressSize,
            out SymbolResult symbol)
        {
            if (address >= _origin && address < _origin + (ulong)_length)
            {
                _referenced.Add(address);
                symbol = new SymbolResult(address, Label(address), FormatterTextKind.Text, SymbolFlags.None);
                return true;
            }

            if (_symbols.TryGetName(address, out var name))
            {
                symbol = new SymbolResult(address, name, FormatterTextKind.Text, SymbolFlags.None);
                return true;
            }


            symbol = default;
            return false;
        }

        private string Label(ulong address) =>
            "L" + (address - _origin).ToString("x4", CultureInfo.InvariantCulture);
    }
}
