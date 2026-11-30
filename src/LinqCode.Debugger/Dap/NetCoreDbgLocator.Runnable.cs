using System.Security.Cryptography;
using System.Text;
using LinqCode.Abstractions.Debugging;

namespace LinqCode.Debugger.Dap;

public static partial class NetCoreDbgLocator
{
    // 可运行判定：执行位、架构兼容性、要不要搬家。只判「能确定是错的」，认不出就放行。
    /// <summary>
    /// 解析出一个**真的能跑起来**的适配器路径：必要时先把适配器镜像到纯 ASCII 目录，
    /// 在 Linux/macOS 上补执行位，并核对二进制与本机平台/架构是否相符。
    /// <para>
    /// netcoredbg 内部按窄字符处理自身路径，只要它的安装目录含非 ASCII 字符（例如
    /// <c>G:\学习demo\...\netcoredbg</c>），启动握手就会失败并在 5 秒后报
    /// <c>Failed command 'configurationDone' : 0x80004005</c>，且不打印任何原因。
    /// 实测对照：同一份二进制放在 <c>C:\nctmp\ntc</c> 下 1 秒内正常命中断点，
    /// 放在中文目录下必然失败，因此启动前必须换到 ASCII 路径，而不是把错误丢给用户。
    /// </para>
    /// <para>
    /// 【为什么只在 Windows 上镜像】窄字符路径是 Windows API 的产物；Linux/macOS 的路径是
    /// UTF-8 字节序列，中文目录照样能启动（实测 <c>~/学习demo/netcoredbg</c> 正常）。
    /// 无条件镜像会让每个 Unix 用户白复制 9 MB，还会让同一个适配器在磁盘上出现两份。
    /// </para>
    /// <para>
    /// 【为什么要碰执行位】Windows 上解压即用，Unix 上少一个 <c>x</c> 位就是
    /// <c>Permission denied</c>，而 Process.Start 只会把它包成一句「无法启动适配器」。
    /// 从 Windows 拷来的二进制、或 zip 解压丢了权限的安装，都在这里自愈。
    /// </para>
    /// </summary>
    /// <param name="configuredPath">显式配置路径（文件或目录）。</param>
    /// <param name="baseDirectory">程序根目录；测试可注入。</param>
    /// <param name="relocationRoot">镜像根目录；测试可注入，默认按 <see cref="ChooseRelocationRoot"/> 选。</param>
    /// <exception cref="DebugSessionException">适配器位于非 ASCII 目录且无法镜像，或缺少执行位且补不上。</exception>
    public static string? ResolveRunnable(
        string? configuredPath = null,
        string? baseDirectory = null,
        string? relocationRoot = null)
    {
        var adapter = Resolve(configuredPath, baseDirectory);
        if (adapter is null)
        {
            return null;
        }

        if (RequiresRelocation(adapter))
        {
            adapter = Relocate(adapter, relocationRoot);
        }

        var runnable = EnsureExecutable(adapter);

        // 最后一道闸：读文件头。错平台/错架构的二进制能通过前面所有检查（存在、有执行位），
        // 只会在 Process.Start 时报 Exec format error，那时候已经没法告诉用户该下哪个包。
        AdapterBinaryProbe.EnsureRunnable(runnable);
        return runnable;
    }

    /// <summary>
    /// Linux/macOS：没有执行位就补上（自愈）；补不上则抛可操作异常，而不是让用户看 Permission denied。
    /// Windows 上执行位不是权限模型的一部分，直接返回。
    /// </summary>
    private static string EnsureExecutable(string adapterPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return adapterPath;
        }

        const UnixFileMode ExecuteBits =
            UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        try
        {
            var mode = File.GetUnixFileMode(adapterPath);
            if ((mode & ExecuteBits) == ExecuteBits)
            {
                return adapterPath;
            }

            File.SetUnixFileMode(adapterPath, mode | ExecuteBits);
            return adapterPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // noexec 挂载点、只读安装目录、无属主权限都会走到这里。
            throw new DebugSessionException(DebugMessages.AdapterNotExecutable(adapterPath, ex.Message), ex)
            {
                Code = DebugErrorCodes.AdapterStartFailed,
            };
        }
    }

    /// <summary>路径里是否含非 ASCII 字符；这类路径会让 netcoredbg 静默失败。</summary>
    public static bool NeedsRelocation(string path)
    {
        foreach (var character in path)
        {
            if (character > 127)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 是否真的要把适配器搬出当前目录：非 ASCII 路径 <b>且</b>在 Windows 上。
    /// </summary>
    /// <remarks>
    /// 「中文目录下 netcoredbg 静默失败」是 Win32 代码页的问题；Linux / macOS 的路径是
    /// UTF-8 字节串，netcoredbg 照原样就能用。所以在 Unix 上多做一次整目录复制只是白花成本。
    /// 单独抽出来是因为这是**平台决定**，不是字符串判断——测试要能分别断言两侧，
    /// 而不是各自散落一个 <c>OperatingSystem.IsWindows()</c>。
    /// </remarks>
    public static bool RequiresRelocation(string path) =>
        OperatingSystem.IsWindows() && NeedsRelocation(path);
}
