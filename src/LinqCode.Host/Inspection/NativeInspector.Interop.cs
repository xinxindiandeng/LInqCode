using System.Runtime.InteropServices;

namespace LinqCode.Host.Inspection;

internal static partial class NativeInspector
{
// 本文件仅有的跨 native 声明面：两个 P/Invoke + 两个结构体 + VirtualQuery 的状态/保护位判据常量。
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
