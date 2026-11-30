using System.Buffers.Binary;
using System.Runtime.InteropServices;
using LinqCode.Abstractions.Debugging;
using LinqCode.Debugger.Dap;
using Xunit;

namespace LinqCode.Debugger.Tests;

/// <summary>
/// 适配器文件头探测：把「放错平台/架构的二进制」在启动前拦下来。
/// 这些用例全部用构造出来的文件头，不需要真的四平台二进制。
/// </summary>
public sealed class AdapterBinaryProbeTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    public void Dispose()
    {
        foreach (var file in _tempFiles)
        {
            try
            {
                var directory = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    [Fact]
    public void InspectReadsPeMachineType()
    {
        var x64 = AdapterBinaryProbe.Inspect(Pe(0x8664));
        Assert.Equal(AdapterBinaryProbe.BinaryPlatform.Windows, x64.Platform);
        Assert.Equal(AdapterBinaryProbe.BinaryArchitecture.X64, x64.Architecture);

        var arm64 = AdapterBinaryProbe.Inspect(Pe(0xAA64));
        Assert.Equal(AdapterBinaryProbe.BinaryArchitecture.Arm64, arm64.Architecture);
    }

    [Fact]
    public void InspectReadsElfMachineType()
    {
        var x64 = AdapterBinaryProbe.Inspect(Elf(0x3E));
        Assert.Equal(AdapterBinaryProbe.BinaryPlatform.Linux, x64.Platform);
        Assert.Equal(AdapterBinaryProbe.BinaryArchitecture.X64, x64.Architecture);

        var arm64 = AdapterBinaryProbe.Inspect(Elf(0xB7));
        Assert.Equal(AdapterBinaryProbe.BinaryArchitecture.Arm64, arm64.Architecture);
    }

    [Fact]
    public void InspectReadsMachOCpuType()
    {
        var arm64 = AdapterBinaryProbe.Inspect(MachO(0x0100_000C));
        Assert.Equal(AdapterBinaryProbe.BinaryPlatform.MacOS, arm64.Platform);
        Assert.Equal(AdapterBinaryProbe.BinaryArchitecture.Arm64, arm64.Architecture);
        Assert.False(arm64.IsUniversal);

        var x64 = AdapterBinaryProbe.Inspect(MachO(0x0100_0007));
        Assert.Equal(AdapterBinaryProbe.BinaryArchitecture.X64, x64.Architecture);
    }

    [Fact]
    public void InspectTreatsMachOFatBinaryAsUniversal()
    {
        var buffer = new byte[64];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, 0xCAFE_BABE);

        var result = AdapterBinaryProbe.Inspect(buffer);

        Assert.Equal(AdapterBinaryProbe.BinaryPlatform.MacOS, result.Platform);
        Assert.True(result.IsUniversal);
        // 通用二进制里两个架构都在，不能拿其中一个去判「架构不符」。
        Assert.Equal(AdapterBinaryProbe.BinaryArchitecture.Unknown, result.Architecture);
    }

    [Fact]
    public void InspectReturnsUnknownWhenThereIsNoRecognizableMagic()
    {
        Assert.Equal(AdapterBinaryProbe.BinaryPlatform.Unknown, AdapterBinaryProbe.Inspect([]).Platform);
        Assert.Equal(
            AdapterBinaryProbe.BinaryPlatform.Unknown,
            AdapterBinaryProbe.Inspect("adapter"u8).Platform);
        Assert.Equal(
            AdapterBinaryProbe.BinaryPlatform.Unknown,
            AdapterBinaryProbe.Inspect(new byte[256]).Platform);

        // 'MZ' 但 e_lfanew 指向垃圾：脚本/自解压外壳常见，不能当成 PE 去启动。
        var fake = new byte[256];
        fake[0] = (byte)'M';
        fake[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(fake.AsSpan(0x3C), 0x40);
        Assert.Equal(AdapterBinaryProbe.BinaryPlatform.Unknown, AdapterBinaryProbe.Inspect(fake).Platform);
    }

    [Fact]
    public void EnsureRunnableRejectsBinaryForAnotherPlatform()
    {
        // 拿「另一个平台」的头：Windows 上喂 ELF，其它平台喂 PE。这样用例在三种宿主上都成立。
        var header = OperatingSystem.IsWindows() ? Elf(0x3E) : Pe(0x8664);
        var path = WriteTempAdapter(header);

        var error = Assert.Throws<DebugSessionException>(() => AdapterBinaryProbe.EnsureRunnable(path));

        Assert.Equal(DebugErrorCodes.AdapterStartFailed, error.Code);
        // 必须点名「文件是哪个平台的」——只说「无法启动」等于没说。
        Assert.Contains(OperatingSystem.IsWindows() ? "Linux" : "Windows", error.Message, StringComparison.Ordinal);
        Assert.Contains("fetch-netcoredbg.ps1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EnsureRunnableRejectsForeignArchitectureOnTheSamePlatform()
    {
        var host = RuntimeInformation.ProcessArchitecture;

        // macOS arm64 + x64 适配器走 Rosetta，是刻意放行的；Windows x64 + x86 走 WOW64，同理。
        if (OperatingSystem.IsMacOS() && host == Architecture.Arm64)
        {
            return;
        }

        if (host is not (Architecture.X64 or Architecture.Arm64))
        {
            return;
        }

        var foreign = host == Architecture.X64 ? Architecture.Arm64 : Architecture.X64;
        var path = WriteTempAdapter(SamePlatformAdapter(foreign));

        var error = Assert.Throws<DebugSessionException>(() => AdapterBinaryProbe.EnsureRunnable(path));

        Assert.Equal(DebugErrorCodes.AdapterStartFailed, error.Code);
        Assert.Contains("架构", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EnsureRunnableLetsUnrecognizedPayloadThrough()
    {
        // 自建适配器、shell 包装脚本都可能认不出；误判的代价比漏判大，所以必须放行。
        var path = WriteTempAdapter("#!/bin/sh\nexec /opt/netcoredbg/netcoredbg \"$@\"\n"u8.ToArray());

        AdapterBinaryProbe.EnsureRunnable(path);
    }

    /// <summary>
    /// 按当前宿主平台构造「同平台、指定架构」的适配器头。
    /// 机器码必须按格式各取各的：PE 的 0xAA64 与 ELF 的 0xB7 都表示 arm64，混用会得到「未知架构」。
    /// </summary>
    private static byte[] SamePlatformAdapter(Architecture architecture)
    {
        if (OperatingSystem.IsWindows())
        {
            return Pe(PeMachine(architecture));
        }

        return OperatingSystem.IsMacOS() ? MachO(MachCpuType(architecture)) : Elf(ElfMachine(architecture));
    }

    private static ushort PeMachine(Architecture architecture) => architecture switch
    {
        Architecture.X64 => 0x8664,
        Architecture.Arm64 => 0xAA64,
        _ => 0x014C,
    };

    private static ushort ElfMachine(Architecture architecture) => architecture switch
    {
        Architecture.X64 => 0x3E,
        Architecture.Arm64 => 0xB7,
        _ => 0x03,
    };

    private static uint MachCpuType(Architecture architecture) => architecture switch
    {
        Architecture.X64 => 0x0100_0007,
        Architecture.Arm64 => 0x0100_000C,
        _ => 7,
    };

    private static byte[] Pe(ushort machine)
    {
        var buffer = new byte[0x100];
        buffer[0] = (byte)'M';
        buffer[1] = (byte)'Z';
        const int peOffset = 0x80;
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(0x3C), peOffset);
        buffer[peOffset] = (byte)'P';
        buffer[peOffset + 1] = (byte)'E';
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(peOffset + 4), machine);
        return buffer;
    }

    private static byte[] Elf(ushort machine)
    {
        var buffer = new byte[64];
        buffer[0] = 0x7F;
        buffer[1] = (byte)'E';
        buffer[2] = (byte)'L';
        buffer[3] = (byte)'F';
        buffer[4] = 2; // 64 位
        buffer[5] = 1; // 小端
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(18), machine);
        return buffer;
    }

    private static byte[] MachO(uint cpuType)
    {
        var buffer = new byte[32];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, 0xFEED_FACF);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(4), cpuType);
        return buffer;
    }

    private string WriteTempAdapter(byte[] content)
    {
        var directory = Path.Combine(Path.GetTempPath(), "LpAdapterProbe", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, OperatingSystem.IsWindows() ? "netcoredbg.exe" : "netcoredbg");
        File.WriteAllBytes(path, content);
        _tempFiles.Add(path);
        return path;
    }
}
