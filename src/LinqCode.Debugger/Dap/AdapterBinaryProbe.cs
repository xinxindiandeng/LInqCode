using System.Buffers.Binary;
using System.Runtime.InteropServices;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

/// <summary>
/// 启动前读适配器的文件头，把「起不来的原因」提前说清楚。
/// <para>
/// 【为什么需要它】把错平台的二进制放进来（Linux 上放 <c>netcoredbg.exe</c>、Windows 上解压
/// <c>linux-amd64.tar.gz</c>、arm64 机器放 x64 包）时，<c>Process.Start</c> 只会抛
/// <c>Exec format error</c> / <c>%1 不是有效的 Win32 应用程序</c>，而包装后的中文文案是
/// 「无法启动适配器」——用户看不出是「下错包」还是「没装好」。
/// </para>
/// <para>
/// 【为什么认不出就放行】自建适配器、shell 包装脚本、被加壳的产物都可能读不出魔数。
/// 这里只做「能确定是错的」判定，绝不因为认不出而阻断启动——误判的代价比漏判大得多。
/// </para>
/// </summary>
internal static class AdapterBinaryProbe
{
    /// <summary>
    /// 只读文件头。PE 的 <c>e_lfanew</c> 理论上可以指到很远，但真实产物都在 0x100 以内；
    /// 4 KB 足够覆盖 PE/ELF/Mach-O 三种格式需要的全部字段。
    /// </summary>
    private const int HeaderBytes = 4096;

    internal enum BinaryPlatform
    {
        Unknown,
        Windows,
        Linux,
        MacOS,
    }

    internal enum BinaryArchitecture
    {
        Unknown,
        X86,
        X64,
        Arm,
        Arm64,
    }

    /// <summary>一次探测的结论：格式 + CPU 架构 + 是否为 Mach-O 通用二进制（fat）。</summary>
    internal readonly record struct ProbeResult(
        BinaryPlatform Platform,
        BinaryArchitecture Architecture,
        bool IsUniversal)
    {
        internal static ProbeResult Unknown => default;
    }

    /// <summary>读文件头并判定格式；文件不可读时返回 <see cref="ProbeResult.Unknown"/>（不抛异常）。</summary>
    internal static ProbeResult ReadFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            // 4 KB 在栈上：xUnit 工作线程默认栈 1 MB，且这里不递归。
            Span<byte> buffer = stackalloc byte[HeaderBytes];
            var read = stream.Read(buffer);
            return Inspect(buffer[..read]);
        }
        catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or NotSupportedException
                                       or ArgumentException)
        {
            return ProbeResult.Unknown;
        }
    }

    /// <summary>纯函数：从字节里判格式。测试直接喂构造的头，不碰磁盘。</summary>
    internal static ProbeResult Inspect(ReadOnlySpan<byte> header)
    {
        // PE：'MZ' 只是 DOS 头；真正的标识在 e_lfanew 指向的 'PE\0\0'。
        if (header.Length >= 0x40 && header[0] == (byte)'M' && header[1] == (byte)'Z')
        {
            return InspectPe(header);
        }

        // ELF：7F 'E' 'L' 'F'
        if (header.Length >= 20
            && header[0] == 0x7F
            && header[1] == (byte)'E'
            && header[2] == (byte)'L'
            && header[3] == (byte)'F')
        {
            return InspectElf(header);
        }

        return header.Length >= 8 ? InspectMachO(header) : ProbeResult.Unknown;
    }

    /// <summary>
    /// 能确定是错平台/错架构就抛 <see cref="DebugSessionException"/>；认不出就放行。
    /// </summary>
    /// <param name="adapterPath">已确定存在且可执行的适配器路径。</param>
    internal static void EnsureRunnable(string adapterPath)
    {
        var probe = ReadFile(adapterPath);
        if (probe.Platform == BinaryPlatform.Unknown)
        {
            return;
        }

        var hostPlatform = HostPlatform();
        if (probe.Platform != hostPlatform)
        {
            throw new DebugSessionException(
                DebugMessages.AdapterWrongPlatform(adapterPath, Describe(probe.Platform), Describe(hostPlatform)))
            {
                Code = DebugErrorCodes.AdapterStartFailed,
            };
        }

        if (probe.Architecture == BinaryArchitecture.Unknown || probe.IsUniversal)
        {
            return;
        }

        if (!IsArchitectureCompatible(hostPlatform, RuntimeInformation.ProcessArchitecture, probe.Architecture))
        {
            throw new DebugSessionException(
                DebugMessages.AdapterArchitectureMismatch(
                    adapterPath,
                    Describe(probe.Architecture),
                    Describe(RuntimeInformation.ProcessArchitecture)))
            {
                Code = DebugErrorCodes.AdapterStartFailed,
            };
        }
    }

    private static ProbeResult InspectPe(ReadOnlySpan<byte> header)
    {
        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(0x3C, 4));
        if (peOffset <= 0 || peOffset + 6 > header.Length)
        {
            return ProbeResult.Unknown;
        }

        // 'PE\0\0' 是判定「这真的是可执行映像」的唯一证据；段对齐过的产物 e_lfanew 可能指向垃圾。
        if (header[peOffset] != (byte)'P'
            || header[peOffset + 1] != (byte)'E'
            || header[peOffset + 2] != 0
            || header[peOffset + 3] != 0)
        {
            return ProbeResult.Unknown;
        }

        var machine = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(peOffset + 4, 2));
        var architecture = machine switch
        {
            0x8664 => BinaryArchitecture.X64,
            0xAA64 => BinaryArchitecture.Arm64,
            0x014C => BinaryArchitecture.X86,
            0x01C0 or 0x01C4 => BinaryArchitecture.Arm,
            _ => BinaryArchitecture.Unknown,
        };
        return new ProbeResult(BinaryPlatform.Windows, architecture, IsUniversal: false);
    }

    private static ProbeResult InspectElf(ReadOnlySpan<byte> header)
    {
        // EI_DATA 在 [5]：1 = 小端，2 = 大端。e_machine 固定在偏移 18，与 32/64 位无关。
        var littleEndian = header[5] != 2;
        var raw = littleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(18, 2))
            : BinaryPrimitives.ReadUInt16BigEndian(header.Slice(18, 2));
        var architecture = raw switch
        {
            0x3E => BinaryArchitecture.X64,
            0xB7 => BinaryArchitecture.Arm64,
            0x03 => BinaryArchitecture.X86,
            0x28 => BinaryArchitecture.Arm,
            _ => BinaryArchitecture.Unknown,
        };
        return new ProbeResult(BinaryPlatform.Linux, architecture, IsUniversal: false);
    }

    private static ProbeResult InspectMachO(ReadOnlySpan<byte> header)
    {
        // Mach-O 有四个魔数（32/64 位 × 两种字节序）外加 fat 头；被误认为 Java class 的 0xCAFEBABE
        // 在这里只会出现在「用户放错文件」的场景，按通用二进制放行即可。
        var magic = BinaryPrimitives.ReadUInt32BigEndian(header[..4]);
        switch (magic)
        {
            case 0xCAFEBABE:
            case 0xBEBAFECA:
                return new ProbeResult(BinaryPlatform.MacOS, BinaryArchitecture.Unknown, IsUniversal: true);

            case 0xFEEDFACE:
            case 0xFEEDFACF:
                return new ProbeResult(
                    BinaryPlatform.MacOS,
                    MapMachCpuType(BinaryPrimitives.ReadUInt32BigEndian(header.Slice(4, 4))),
                    IsUniversal: false);

            case 0xCEFAEDFE:
            case 0xCFFAEDFE:
                return new ProbeResult(
                    BinaryPlatform.MacOS,
                    MapMachCpuType(BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(4, 4))),
                    IsUniversal: false);

            default:
                return ProbeResult.Unknown;
        }
    }

    private static BinaryArchitecture MapMachCpuType(uint cpuType) => cpuType switch
    {
        0x0100_0007 => BinaryArchitecture.X64,
        0x0100_000C => BinaryArchitecture.Arm64,
        7 => BinaryArchitecture.X86,
        12 => BinaryArchitecture.Arm,
        _ => BinaryArchitecture.Unknown,
    };

    /// <summary>
    /// 架构能不能跑。两条翻译通道必须放行，否则会误杀能用的安装：
    /// macOS arm64 上的 Rosetta 2 跑 x64、Windows x64 上的 WOW64 跑 x86。反向都不行。
    /// </summary>
    private static bool IsArchitectureCompatible(
        BinaryPlatform hostPlatform,
        Architecture hostArchitecture,
        BinaryArchitecture fileArchitecture)
    {
        var file = fileArchitecture switch
        {
            BinaryArchitecture.X64 => Architecture.X64,
            BinaryArchitecture.Arm64 => Architecture.Arm64,
            BinaryArchitecture.X86 => Architecture.X86,
            BinaryArchitecture.Arm => Architecture.Arm,
            _ => Architecture.X64,
        };

        if (file == hostArchitecture)
        {
            return true;
        }

        return hostPlatform switch
        {
            BinaryPlatform.MacOS => hostArchitecture == Architecture.Arm64 && file == Architecture.X64,
            BinaryPlatform.Windows => hostArchitecture is Architecture.X64 or Architecture.Arm64
                                      && file == Architecture.X86,
            _ => false,
        };
    }

    private static BinaryPlatform HostPlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            return BinaryPlatform.Windows;
        }

        return OperatingSystem.IsMacOS() ? BinaryPlatform.MacOS : BinaryPlatform.Linux;
    }

    private static string Describe(BinaryPlatform platform) => platform switch
    {
        BinaryPlatform.Windows => "Windows",
        BinaryPlatform.Linux => "Linux",
        BinaryPlatform.MacOS => "macOS",
        _ => "未知平台",
    };

    private static string Describe(Architecture architecture) => architecture switch
    {
        Architecture.X86 => "x86（32 位）",
        Architecture.X64 => "x64",
        Architecture.Arm => "arm（32 位）",
        Architecture.Arm64 => "arm64",
        _ => architecture.ToString(),
    };

    private static string Describe(BinaryArchitecture architecture) => architecture switch
    {
        BinaryArchitecture.X86 => "x86（32 位）",
        BinaryArchitecture.X64 => "x64",
        BinaryArchitecture.Arm => "arm（32 位）",
        BinaryArchitecture.Arm64 => "arm64",
        _ => "未知架构",
    };
}
