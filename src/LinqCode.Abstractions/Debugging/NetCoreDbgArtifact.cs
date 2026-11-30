using System.Runtime.InteropServices;

namespace LinqCode.Abstractions.Debugging;

/// <summary>
/// netcoredbg 官方产物按平台切分的真值：适配器文件名、shim 文件名、安装包名。
/// <para>
/// 【为什么单独抽一层】这三件事此前散在三处——定位器里写死 <c>netcoredbg.exe</c>、
/// 缺失文案里写死 <c>netcoredbg-win64.zip</c>、构建目标里写死 <c>*.dll</c>。
/// 一加 Linux/macOS 就变成「能找到文件但提示用户下错包」的错位，所以 C# 侧只留这一份表。
/// </para>
/// <para>
/// 真相仍在 <c>scripts/fetch-netcoredbg.ps1</c> 的下载表里（含 SHA-256，无法放进 C#）；
/// 新增平台时两处一起改，README 的表格是给人看的第三份。
/// </para>
/// </summary>
public sealed class NetCoreDbgArtifact
{
    private NetCoreDbgArtifact(
        string runtimeIdentifier,
        string adapterFileName,
        string shimFileName,
        string archiveName)
    {
        RuntimeIdentifier = runtimeIdentifier;
        AdapterFileName = adapterFileName;
        ShimFileName = shimFileName;
        ArchiveName = archiveName;
    }

    /// <summary>RID，例如 <c>linux-x64</c>。</summary>
    public string RuntimeIdentifier { get; }

    /// <summary>可执行文件名：Windows 带 <c>.exe</c>，其余平台没有扩展名。</summary>
    public string AdapterFileName { get; }

    /// <summary>启动目标进程所需的运行时 shim：<c>dbgshim.dll</c> / <c>libdbgshim.so</c> / <c>libdbgshim.dylib</c>。</summary>
    public string ShimFileName { get; }

    /// <summary>官方安装包名；没有官方构建时为空串。</summary>
    public string ArchiveName { get; }

    /// <summary>上游是否为该平台提供构建。为 <c>false</c> 时调试功能如实不可用，不做假回退。</summary>
    public bool IsSupported => ArchiveName.Length > 0;

    /// <summary>
    /// 按 RID 取平台产物。官方没有构建的 RID 返回「不支持」，文件名按 **RID 前缀**推断
    /// （只为文案读起来正常；见 <c>ForFamily</c> 里为什么不按宿主 OS 猜）。
    /// </summary>
    public static NetCoreDbgArtifact For(string? runtimeIdentifier)
    {
        switch (runtimeIdentifier)
        {
            case "win-x64":
                return new NetCoreDbgArtifact("win-x64", "netcoredbg.exe", "dbgshim.dll", "netcoredbg-win64.zip");
            case "linux-x64":
                return new NetCoreDbgArtifact("linux-x64", "netcoredbg", "libdbgshim.so", "netcoredbg-linux-amd64.tar.gz");
            case "linux-arm64":
                return new NetCoreDbgArtifact("linux-arm64", "netcoredbg", "libdbgshim.so", "netcoredbg-linux-arm64.tar.gz");
            case "osx-arm64":
                return new NetCoreDbgArtifact("osx-arm64", "netcoredbg", "libdbgshim.dylib", "netcoredbg-osx-arm64.zip");
            // 上游 3.2.0-1092 没有 osx-x64（Intel Mac）构建：arm64 二进制在 x64 上起不来，不能顶替。
            case "osx-x64":
                return new NetCoreDbgArtifact("osx-x64", "netcoredbg", "libdbgshim.dylib", string.Empty);
            default:
                return ForFamily(runtimeIdentifier);
        }
    }

    /// <summary>
    /// 官方构建之外的同族 RID（<c>linux-musl-x64</c>、<c>win-arm64</c>、未来新增的 arm64 mac 变体…）：
    /// 文件名按 **RID 前缀**推断，不按宿主 OS。
    /// <para>
    /// 【为什么不能按宿主】在 Windows 构建机上问「<c>linux-musl-x64</c> 叫什么」，旧实现在
    /// <c>OperatingSystem.IsWindows()</c> 分支里回答 <c>netcoredbg.exe</c> / <c>dbgshim.dll</c>——
    /// 于是一句给 Alpine 用户看的提示，教他去下 Windows 的文件。判定依据必须来自被描述的对象（RID），
    /// 而不是描述者所在的环境。
    /// </para>
    /// </summary>
    private static NetCoreDbgArtifact ForFamily(string? runtimeIdentifier)
    {
        var rid = string.IsNullOrWhiteSpace(runtimeIdentifier) ? "unknown" : runtimeIdentifier;

        // win-*：PE 可执行带 .exe，shim 是 dbgshim.dll。
        if (rid.StartsWith("win", StringComparison.OrdinalIgnoreCase))
        {
            return new NetCoreDbgArtifact(rid, "netcoredbg.exe", "dbgshim.dll", string.Empty);
        }

        // osx-* 与 maccatalyst-*：Mach-O，无扩展名，shim 是 libdbgshim.dylib。
        if (rid.StartsWith("osx", StringComparison.OrdinalIgnoreCase)
            || rid.StartsWith("maccatalyst", StringComparison.OrdinalIgnoreCase))
        {
            return new NetCoreDbgArtifact(rid, "netcoredbg", "libdbgshim.dylib", string.Empty);
        }

        // 其余（linux-*、freebsd-*、browser-wasm…）按 ELF / 无扩展名处理；认错也只是文案不准，
        // 因为 IsSupported 已经是 false，程序不会真的去启动它。
        return new NetCoreDbgArtifact(rid, "netcoredbg", "libdbgshim.so", string.Empty);
    }

    /// <summary>当前进程所在的平台。</summary>
    public static NetCoreDbgArtifact Current { get; } =
        For(RuntimeInformation.RuntimeIdentifier);
}
