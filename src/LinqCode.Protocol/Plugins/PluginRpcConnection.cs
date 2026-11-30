using System.IO.Pipes;

namespace LinqCode.Protocol.Plugins;

/// <summary>进程插件命名管道：宿主建服务端，子进程按名称连接。</summary>
public static class PluginRpcConnection
{
    /// <summary>Unix 下 socket 路径 <c>sun_path</c> 的硬上限（含结尾 NUL）。</summary>
    private const int UnixSocketPathLimit = 104;

    /// <summary>.NET 在 Unix 上给命名管道加的前缀。</summary>
    private const string UnixPipeFilePrefix = "CoreFxPipe_";

    public static NamedPipeServerStream CreateServerStream(string pipeName)
    {
        EnsureNameFitsUnixSocketPath(pipeName);
        return new(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    }

    public static NamedPipeClientStream CreateClientStream(string pipeName) =>
        new(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);

    /// <summary>
    /// 判断管道名在当前临时目录下能否落成 Unix socket 文件。Windows 恒为 <c>true</c>。
    /// </summary>
    /// <param name="pipeName">管道名。</param>
    /// <param name="tempPathLength">
    /// 临时目录路径的字节数；传负数表示用当前进程的 <see cref="Path.GetTempPath"/>。
    /// 显式传值时是纯算术（不看当前平台），让「macOS 的 TMPDIR 比 Linux 的 /tmp 长」
    /// 这件事可以在任何平台上被测试覆盖。
    /// </param>
    public static bool FitsUnixSocketPath(string pipeName, int tempPathLength = -1)
    {
        ArgumentNullException.ThrowIfNull(pipeName);

        if (tempPathLength < 0)
        {
            // Windows 用内核对象名（上限 256 字符），没有 Unix socket 路径这回事。
            if (OperatingSystem.IsWindows())
            {
                return true;
            }

            tempPathLength = Path.GetTempPath().Length;
        }

        // +1 是结尾 NUL：sun_path 的 104 是含 NUL 的总容量。
        return tempPathLength + UnixPipeFilePrefix.Length + pipeName.Length + 1 <= UnixSocketPathLimit;
    }

    /// <summary>
    /// Unix 上命名管道会落成 <c>$TMPDIR/CoreFxPipe_&lt;name&gt;</c> 的 socket 文件，
    /// 名字一长就撞 <c>sun_path</c> 的 104 字节上限。
    /// </summary>
    /// <remarks>
    /// 【为什么要在建流之前拦】超限时 .NET 抛的是路径长度类异常，看不出「是我的管道名太长」，
    /// 更难看出「同一个名字在 Linux 上没事、在 macOS 上必挂」——macOS 的 TMPDIR 是
    /// <c>/var/folders/xx/xxxxxxxx/T/</c>（约 47 字符），比 Linux 的 <c>/tmp</c> 长 40 来个字符，
    /// 47 字符的管道名在两者之间正好跨过上限。CI 上的表现是一整个进程插件测试类在 0.8 秒内全红，
    /// 而本地 Windows / Linux 全绿，很容易被误判成「插件实现的 bug」。
    /// </remarks>
    private static void EnsureNameFitsUnixSocketPath(string pipeName)
    {
        if (!FitsUnixSocketPath(pipeName))
        {
            throw new ArgumentOutOfRangeException(
                nameof(pipeName),
                $"管道名在 Unix 上的实际路径超过 {UnixSocketPathLimit} 字节上限："
                + $"TMPDIR({Path.GetTempPath().Length}) + {UnixPipeFilePrefix.Length} + 名字({pipeName.Length}) + 1。"
                + "缩短名字，或改用更短的临时目录。");
        }
    }
}
