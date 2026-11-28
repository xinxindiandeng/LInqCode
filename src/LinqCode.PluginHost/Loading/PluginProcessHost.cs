using System.Diagnostics;
using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;

namespace LinqCode.PluginHost.Loading;

/// <summary>插件进程宿主：需 process 权限且可执行文件在白名单内；参数显式传递。</summary>
internal sealed class PluginProcessHost : IPluginProcessHost
{
    /// <summary>
    /// 单次插件进程的兜底寿命。没有它，插件挂死且调用方不取消时宿主会永久等待
    /// （插件作者漏了退出分支是最常见的 bug）。
    /// </summary>
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(5);

    private readonly PluginPermissions _granted;
    private readonly HashSet<string> _whitelist;

    public PluginProcessHost(PluginPermissions granted, IEnumerable<string> whitelist)
    {
        _granted = granted;
        _whitelist = new HashSet<string>(
            whitelist.Where(entry => !string.IsNullOrWhiteSpace(entry)),
            StringComparer.OrdinalIgnoreCase);
    }

    public async Task<int> RunAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        if ((_granted & PluginPermissions.Process) != PluginPermissions.Process)
        {
            throw new PluginPermissionException("process", "插件未获得 process 权限");
        }

        if (!IsWhitelisted(fileName))
        {
            throw new PluginPermissionException("process", $"可执行文件不在白名单：{fileName}");
        }

        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var argument in arguments ?? Array.Empty<string>())
        {
            info.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = info };
        if (!process.Start())
        {
            throw new PluginPermissionException("process", $"进程启动失败：{fileName}");
        }

        try
        {
            // 调用方取消与超时是两种语义：前者原样抛，后者要杀进程并给出可诊断的错误。
            using var timeout = new CancellationTokenSource(DefaultTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeout.Token);

            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new PluginPermissionException(
                "process",
                $"插件进程超过 {DefaultTimeout.TotalMinutes:0} 分钟未退出，已终止：{fileName}");
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return process.ExitCode;
    }

    private bool IsWhitelisted(string fileName)
    {
        var name = Path.GetFileName(fileName);
        return _whitelist.Contains(fileName) || _whitelist.Contains(name);
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
