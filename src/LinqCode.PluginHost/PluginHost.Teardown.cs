using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Extensibility;
using LinqCode.PluginHost.Discovery;
using LinqCode.PluginHost.Loading;
using LinqCode.PluginHost.Modules;
using LinqCode.PluginHost.Permissions;
using Microsoft.Extensions.Logging;

namespace LinqCode.PluginHost;

public sealed partial class PluginHost
{
    private async Task ShutdownActiveAsync(PluginHandle handle, CancellationToken cancellationToken)
    {
        var plugin = handle.Plugin;
        var context = handle.Context;
        if (plugin is not null)
        {
            using var timeout = new CancellationTokenSource(_options.ShutdownTimeout);
            try
            {
                await plugin
                    .ShutdownAsync(timeout.Token)
                    .AsTask()
                    .WaitAsync(timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "插件关闭异常：{PluginId}", handle.Manifest.Id);
            }
        }

        try
        {
            context?.Close();
        }
        catch (ObjectDisposedException)
        {
        }

        if (handle.ProcessSession is not null)
        {
            // 进程插件没有 ALC 可卸，停掉子进程并关管道即可；DetachAsync 幂等。
            await _processLoader.DetachAsync(handle.Manifest.Id).ConfigureAwait(false);
            handle.ProcessSession = null;
        }

        _registry.RemovePlugin(handle.Manifest.Id);
    }

    private async Task DetachAsync(PluginHandle handle, bool probeCollection)
    {
        if (handle.ProcessSession is not null)
        {
            await _processLoader.DetachAsync(handle.Manifest.Id).ConfigureAwait(false);
        }

        var loadContext = handle.LoadContext;
        var probe = handle.Probe;
        handle.ClearReferences();
        try
        {
            loadContext?.Unload();
        }
        catch (InvalidOperationException)
        {
        }

        if (!probeCollection || probe is null)
        {
            return;
        }

        // 与 ModuleManager.ProbeUnloadAsync 对齐：每轮之间让出线程，避免连续 10 轮
        // Gen2 回收 + 终结器等待把 UI 线程卡住。
        for (var attempt = 0; attempt < 10 && probe.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            if (probe.IsAlive)
            {
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        if (probe.IsAlive)
        {
            handle.ErrorCode = PluginErrorCodes.UnloadLeak;
            handle.ErrorMessage = "插件未能完全卸载，将在重启后释放";
            _logger?.LogWarning("PLG015 插件未能完全卸载：{PluginId}", handle.Manifest.Id);
        }
    }
}
