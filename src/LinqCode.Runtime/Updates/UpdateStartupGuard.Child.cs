using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using LinqCode.Abstractions.Storage;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

public static partial class UpdateStartupGuard
{
    // 起子进程并等它就绪：找可执行文件、传环境变量、ready.ok 超时判定、子进程报回的版本。
    private static string? FindExecutable(string versionDirectory)
    {
        if (!Directory.Exists(versionDirectory))
        {
            return null;
        }

        var candidates = new List<string>();
        if (Path.GetFileName(Environment.ProcessPath) is { Length: > 0 } current)
        {
            candidates.Add(current);
        }

        candidates.Add("LinqCode.exe");
        candidates.Add("LinqCode.Arc.exe");

        foreach (var name in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(versionDirectory, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static Process? StartChild(string executable, string installRoot, Action<string>? log)
    {
        try
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable)!,
            };
            startInfo.Environment[ChildVariable] = "1";
            startInfo.Environment[InstallRootVariable] = installRoot;
            return Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            log?.Invoke($"拉起 {executable} 失败：{ex.Message}");
            return null;
        }
    }

    private static ChildStatus WaitForReady(Process child, string readyPath)
    {
        var deadline = DateTime.UtcNow + ReadyTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(readyPath))
            {
                return ChildStatus.Ready;
            }

            if (child.HasExited)
            {
                return child.ExitCode == 0 ? ChildStatus.ExitedCleanly : ChildStatus.Crashed;
            }

            Thread.Sleep(100);
        }

        try
        {
            child.Kill(entireProcessTree: true);
            child.WaitForExit(2000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // 已经退出或无权结束：按失败处理即可。
        }

        return ChildStatus.TimedOut;
    }

    private static string ResolveRunningVersion()
    {
        var informational = Assembly.GetEntryAssembly()?
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrWhiteSpace(informational) ? "0.0.0" : informational;
    }
}
