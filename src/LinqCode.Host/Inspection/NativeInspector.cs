using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Iced.Intel;
using LinqCode.Abstractions.Inspection;

namespace LinqCode.Host.Inspection;

/// <summary>在宿主进程内加载编译产物，对指定方法做 JIT 并反汇编本机代码。</summary>
internal static class NativeInspector
{
    private const int MaxInstructions = 2048;
    private const int MaxCodeBytes = 8192;

    public static NativeInspectionResult Inspect(NativeInspectionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.AssemblyPath) || !File.Exists(request.AssemblyPath))
        {
            return new NativeInspectionResult([], [$"找不到编译产物：{request.AssemblyPath}"]);
        }

        var fullPath = Path.GetFullPath(request.AssemblyPath);
        var directory = Path.GetDirectoryName(fullPath)!;
        var context = new AssemblyLoadContext("lp-inspect-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        context.Resolving += (_, name) => Resolve(context, directory, name);

        try
        {
            var assembly = context.LoadFromAssemblyPath(fullPath);
            var module = assembly.ManifestModule;
            var symbols = BuildSymbols(assembly);
            var methods = new List<NativeMethodDisassembly>(request.MetadataTokens.Count);
            foreach (var token in request.MetadataTokens)
            {
                methods.Add(Disassemble(module, token, symbols));
            }

            return new NativeInspectionResult(methods, ["原生视图来自当前进程 JIT，仅对当前架构与运行时有效。"]);
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or FileLoadException)
        {
            return new NativeInspectionResult([], [$"无法加载编译产物：{ex.Message}"]);
        }
        finally
        {
            context.Unload();
        }
    }

    private static NativeMethodDisassembly Disassemble(Module module, int token, SymbolMap symbols)
    {
        MethodBase? method;
        try
        {
            method = module.ResolveMethod(token);
        }
        catch (Exception ex) when (ex is ArgumentException or BadImageFormatException or TypeLoadException)
        {
            return new NativeMethodDisassembly(token, $"token 0x{token:X8}", [], ex.Message);
        }

        var name = DisplayName(method);
        if (method is null)
        {
            return new NativeMethodDisassembly(token, name, [], "无法解析方法元数据。");
        }

        if (method.ContainsGenericParameters)
        {
            return new NativeMethodDisassembly(token, name, [], "开放泛型方法无法预编译。");
        }

        try
        {
            var handle = method.MethodHandle;
            RuntimeHelpers.PrepareMethod(handle);
            var address = ResolveEntry(handle.GetFunctionPointer());
            var code = ReadCode(address, CodeLength(address, symbols, out var exact));
            if (code.Length == 0)
            {
                return new NativeMethodDisassembly(token, name, [], "无法读取本机代码内存。");
            }

            return new NativeMethodDisassembly(token, name, Decode(address, code, symbols, exact));
        }
        catch (Exception ex)
        {
            return new NativeMethodDisassembly(token, name, [], $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static Assembly? Resolve(AssemblyLoadContext context, string directory, AssemblyName name)
    {
        var candidate = Path.Combine(directory, name.Name + ".dll");
        if (File.Exists(candidate))
        {
            return context.LoadFromAssemblyPath(candidate);
        }

        return AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly => string.Equals(
                assembly.GetName().Name,
                name.Name,
                StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>为编译产物中的方法预编译并记录地址，反汇编时用真实符号代替裸地址。</summary>
    private static SymbolMap BuildSymbols(Assembly assembly)
    {
        var map = new SymbolMap();
        foreach (var type in SafeGetTypes(assembly))
        {
            if (type.ContainsGenericParameters)
            {
                continue;
            }

            const BindingFlags declared = BindingFlags.DeclaredOnly
                | BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.Public | BindingFlags.NonPublic;

            foreach (var method in type.GetMethods(declared))
            {
                map.Add(method);
            }

            foreach (var constructor in type.GetConstructors(declared))
            {
                map.Add(constructor);
            }

            if (!type.IsInterface)
            {
                foreach (var contract in type.GetInterfaces())
                {
                    InterfaceMapping mapping;
                    try
                    {
                        mapping = type.GetInterfaceMap(contract);
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                        or InvalidOperationException or TypeLoadException)
                    {
                        continue;
                    }

                    foreach (var target in mapping.TargetMethods)
                    {
                        map.Add(target);
                    }
                }
            }
        }

        return map;
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null).Select(type => type!);
        }
    }

    private static string DisplayName(MethodBase? method)
    {
        if (method is null)
        {
            return "?";
        }

        var type = method.DeclaringType is null ? string.Empty : method.DeclaringType.FullName + ".";
        var parameters = string.Join(", ", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType)));
        return $"{type}{method.Name} ({parameters})";
    }

    private static string TypeName(Type? type)
    {
        if (type is null)
        {
            return "?";
        }

        if (type.IsByRef)
        {
            return TypeName(type.GetElementType()) + "&";
        }

        if (type.IsPointer)
        {
            return TypeName(type.GetElementType()) + "*";
        }

        if (type.IsArray)
        {
            return TypeName(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            return $"{StripArity(definition.Name)}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
        }

        return StripArity(type.Name);
    }

    private static string StripArity(string name)
    {
        var index = name.IndexOf('`', StringComparison.Ordinal);
        return index < 0 ? name : name[..index];
    }

    private static ulong ResolveEntry(IntPtr entry)
    {
        var address = (ulong)entry;
        for (var depth = 0; depth < 3; depth++)
        {
            var next = ResolveOnce(address);
            if (next == address)
            {
                break;
            }

            address = next;
        }

        return address;
    }

    private static ulong ResolveOnce(ulong entry)
    {
        var header = ReadCode(entry, 24);
        if (header.Length >= 6 && header[0] == 0xFF && header[1] == 0x25)
        {
            var slot = (ulong)((long)entry + 6 + BitConverter.ToInt32(header, 2));
            var cell = ReadCode(slot, sizeof(ulong));
            if (cell.Length == sizeof(ulong) && BitConverter.ToUInt64(cell, 0) is var target && target != 0)
            {
                return target;
            }

            return slot;
        }

        if (header.Length >= 5 && header[0] == 0xE9)
        {
            var displacement = BitConverter.ToInt32(header, 1);
            return (ulong)((long)entry + 5 + displacement);
        }

        if (header.Length >= 12 && header[0] == 0x48 && header[1] == 0xB8
            && header[10] == 0xFF && header[11] == 0xE0)
        {
            return BitConverter.ToUInt64(header, 2);
        }

        // 值类型方法的装箱桩：add rcx,8; mov rax, imm64; [mov rax,[rax];] jmp rax
        if (header.Length >= 16 && header[0] == 0x48 && header[1] == 0x83 && header[2] == 0xC1
            && header[4] == 0x48 && header[5] == 0xB8)
        {
            var slot = BitConverter.ToUInt64(header, 6);
            if (header.Length >= 19 && header[14] == 0x48 && header[15] == 0x8B && header[16] == 0x00
                && header[17] == 0xFF && header[18] == 0xE0)
            {
                var cell = ReadCode(slot, sizeof(ulong));
                if (cell.Length == sizeof(ulong) && BitConverter.ToUInt64(cell, 0) is var target && target != 0)
                {
                    return target;
                }
            }

            return slot;
        }

        return entry;
    }

    private static byte[] ReadCode(ulong address, int size)
    {
        if (address == 0)
        {
            return [];
        }

        var pointer = unchecked((nint)address);
        if (VirtualQuery(pointer, out var info, Marshal.SizeOf<MemoryBasicInformation>()) == 0
            || info.State != MemoryCommit
            || (info.Protect & MemoryNoAccess) != 0)
        {
            return [];
        }

        var regionStart = (ulong)info.BaseAddress.ToInt64();
        var available = info.RegionSize.ToInt64() - (long)(address - regionStart);
        if (available <= 0)
        {
            return [];
        }

        var length = (int)Math.Min(size, available);
        var buffer = new byte[length];
        try
        {
            Marshal.Copy(pointer, buffer, 0, length);
            return buffer;
        }
        catch (Exception ex) when (ex is ArgumentException or AccessViolationException)
        {
            return [];
        }
    }

    /// <summary>JIT 方法在动态函数表中登记了精确的起止地址；缺失时退回符号表估算。</summary>
    private static int CodeLength(ulong address, SymbolMap symbols, out bool exact)
    {
        var entry = RtlLookupFunctionEntry(address, out var imageBase, IntPtr.Zero);
        if (entry != IntPtr.Zero)
        {
            var function = Marshal.PtrToStructure<RuntimeFunction>(entry);
            var end = imageBase + function.EndAddress;
            if (end > address && end - address <= MaxCodeBytes)
            {
                exact = true;
                return (int)(end - address);
            }
        }

        exact = false;
        return symbols.LengthOf(address);
    }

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

    private sealed class SymbolMap
    {
        private readonly SortedDictionary<ulong, string> _nameByAddress = [];
        private readonly HashSet<ulong> _codeStarts = [];
        private ulong[] _addresses = [];

        public void Add(MethodBase method)
        {
            if (method.ContainsGenericParameters || method.DeclaringType?.ContainsGenericParameters == true)
            {
                return;
            }

            try
            {
                if (method.GetMethodBody() is null)
                {
                    return;
                }

                RuntimeHelpers.PrepareMethod(method.MethodHandle);
                var pointer = method.MethodHandle.GetFunctionPointer();
                var address = ResolveEntry(pointer);
                var symbol = MethodSymbol(method);
                _nameByAddress.TryAdd((ulong)pointer, symbol);
                _nameByAddress.TryAdd(address, symbol);
                _codeStarts.Add(address);
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
                or ArgumentException or TypeLoadException or BadImageFormatException
                or System.Security.SecurityException)
            {
                // 无法 JIT 的方法不参与符号解析。
            }
        }

        public bool TryGetName(ulong address, out string name)
        {
            if (_nameByAddress.TryGetValue(address, out var found))
            {
                name = found;
                return true;
            }

            var resolved = ResolveEntry(unchecked((nint)address));
            return _nameByAddress.TryGetValue(resolved, out name!);
        }

        public bool IsMethodStart(ulong address) => _nameByAddress.ContainsKey(address);

        /// <summary>按已知方法起始地址估算当前方法代码上界，避免把相邻方法一起反汇编。</summary>
        public int LengthOf(ulong address)
        {
            if (_addresses.Length == 0)
            {
                _addresses = _codeStarts.Order().ToArray();
            }

            foreach (var candidate in _addresses)
            {
                if (candidate <= address)
                {
                    continue;
                }

                var length = (long)(candidate - address);
                return length is > 0 and <= MaxCodeBytes ? (int)length : MaxCodeBytes;
            }

            return MaxCodeBytes;
        }

        private static string MethodSymbol(MethodBase method)
        {
            var type = method.DeclaringType is null ? string.Empty : method.DeclaringType.FullName + ".";
            var parameters = string.Join(", ", method.GetParameters().Select(parameter => ParameterName(parameter.ParameterType)));
            return $"{type}{method.Name}({parameters})";
        }

        private static string ParameterName(Type type)
        {
            if (type.IsByRef)
            {
                return ParameterName(type.GetElementType()!) + " ByRef";
            }

            if (type.IsArray)
            {
                return ParameterName(type.GetElementType()!) + "[]";
            }

            if (type.IsGenericParameter)
            {
                return type.Name;
            }

            if (type.IsGenericType && !type.IsGenericTypeDefinition)
            {
                var definition = type.GetGenericTypeDefinition();
                var arguments = string.Join(", ", type.GetGenericArguments().Select(ParameterName));
                return definition.Name + "<" + arguments + ">";
            }

            return type.FullName ?? type.Name;
        }
    }

    private const uint MemoryCommit = 0x1000;
    private const uint MemoryNoAccess = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    private struct RuntimeFunction
    {
        public uint BeginAddress;
        public uint EndAddress;
        public uint UnwindInfoAddress;
    }

    [DllImport("ntdll.dll")]
    private static extern IntPtr RtlLookupFunctionEntry(
        ulong controlPc,
        out ulong imageBase,
        IntPtr historyTable);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public IntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll")]
    private static extern nint VirtualQuery(
        IntPtr address,
        out MemoryBasicInformation information,
        int length);
}
