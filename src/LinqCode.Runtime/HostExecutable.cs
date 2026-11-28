using System.IO;

namespace LinqCode.Runtime;

/// <summary>
/// 跨平台定位随包的检查/执行宿主。Windows 的 apphost 叫 <c>LinqCode.Host.exe</c>，
/// Linux / macOS 没有扩展名，直接写死 <c>.exe</c> 会让原生反汇编与进程隔离在 Arc 的跨平台包里失效。
/// </summary>
public static class HostExecutable
{
    public static string FileName => OperatingSystem.IsWindows() ? "LinqCode.Host.exe" : "LinqCode.Host";

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, FileName);
}
