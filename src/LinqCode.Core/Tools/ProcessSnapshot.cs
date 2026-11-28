using System.Diagnostics;

namespace LinqCode.Core.Tools;

/// <summary>进程监视器里的一行。</summary>
public sealed record ProcessInfo(int Id, string Name, long WorkingSetBytes, DateTimeOffset? StartedAt, bool Responding);

/// <summary>
/// 进程快照：工具菜单「进程监视器」与自动更新前收敛残留进程共用。
/// </summary>
/// <remarks>
/// 逐进程容错是刻意的：Windows 上大量系统进程会因权限不足读不到
/// <c>StartTime</c>/<c>Responding</c>，一处抛异常不该让整张表变空。
/// </remarks>
public static class ProcessSnapshot
{
    /// <summary>
    /// 抓一份快照。<paramref name="names"/> 为空表示不过滤；否则只保留名称命中的进程（忽略大小写）。
    /// 默认排除当前进程——用户想看的是「还有哪些 Lp 进程在跑」。
    /// </summary>
    public static IReadOnlyList<ProcessInfo> Capture(IEnumerable<string>? names = null, int? excludePid = null)
    {
        var filters = names?
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name.Trim())
            .ToArray();
        var excluded = excludePid ?? Environment.ProcessId;

        var result = new List<ProcessInfo>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == excluded)
                {
                    continue;
                }

                string name;
                try
                {
                    name = process.ProcessName;
                }
                catch (InvalidOperationException)
                {
                    continue;
                }

                if (filters is { Length: > 0 }
                    && !filters.Any(filter => name.Equals(filter, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                result.Add(new ProcessInfo(
                    process.Id,
                    name,
                    TryGet(() => process.WorkingSet64),
                    TryGet(() => new DateTimeOffset(process.StartTime)),
                    TryGet(() => process.Responding)));
            }
        }

        return result
            .OrderBy(info => info.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(info => info.Id)
            .ToArray();
    }

    /// <summary>结束进程；失败时把原因写进 <paramref name="error"/>，不抛异常。</summary>
    public static bool TryKill(int pid, out string error)
    {
        error = string.Empty;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited)
            {
                return true;
            }

            process.Kill(entireProcessTree: true);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            error = ex.Message;
            return false;
        }
    }

    private static T? TryGet<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (
            ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return default;
        }
    }
}
