using System.Runtime.InteropServices;

namespace LinqCode.Host.Inspection;

internal static partial class NativeInspector
{
// 裸地址三段：跳板解析（ResolveEntry/ResolveOnce）→ 定长（CodeLength）→ 读数（ReadCode）。三者必须同片：改边界不改读数就是越界读。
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
}
