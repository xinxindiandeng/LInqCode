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
    public Task<PluginLoadReport> LoadAllAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return Task.FromResult(PluginLoadReport.Empty);
        }

        Task<PluginLoadReport> task;
        lock (_gate)
        {
            if (_loaded)
            {
                // 全部成功之前不置位 _loaded：失败（或调用方取消后重试）必须还能重新加载。
                return Task.FromResult(CreateReportLocked());
            }

            // 用 Task.Run 队列化启动：LoadAllCoreAsync 的同步段（CreateEnvironment + 发现，
            // 含目录枚举与逐插件体积/签名校验的磁盘 IO）不再在 _gate 锁内、也不在调用方
            // 线程（可能是 UI 线程）上执行；锁只包住单飞置位本身。
            task = _loadTask ??= Task.Run(LoadAllCoreAsync);
        }

        return cancellationToken.CanBeCanceled ? task.WaitAsync(cancellationToken) : task;
    }

    private async Task<PluginLoadReport> LoadAllCoreAsync()
    {
        var addedHandles = new List<PluginHandle>();
        var addedInvalid = new List<PluginDescriptor>();
        try
        {
            var environment = CreateEnvironment();
            var discovered = PluginDiscovery.Discover(
                _options.PluginRoots,
                environment,
                _options.DiscoveryCache);
            var results = new List<PluginLoadResult>();
            var handles = new List<PluginHandle>();
            var loadable = new List<PluginHandle>();

            foreach (var item in discovered)
            {
                if (!item.IsValid)
                {
                    var descriptor = ToRejectedDescriptor(item);
                    lock (_gate)
                    {
                        _invalid.Add(descriptor);
                    }

                    addedInvalid.Add(descriptor);
                    results.Add(new PluginLoadResult(
                        descriptor.Id,
                        false,
                        PluginState.Rejected,
                        item.ErrorCode,
                        item.ErrorMessage));
                    continue;
                }

                var manifest = item.Manifest!;
                var handle = new PluginHandle(item.Directory, manifest);
                addedHandles.Add(handle);
                handles.Add(handle);
                AddHandle(handle);

                if (_unloaded.Contains(manifest.Id))
                {
                    handle.State = PluginState.Unloaded;
                    continue;
                }

                if (_stateStore.IsDisabled(manifest.Id))
                {
                    handle.State = PluginState.Disabled;
                    continue;
                }

                if (manifest.IsLazy)
                {
                    // 清单已声明贡献，但程序集不加载；首次命令调用时再激活。
                    handle.State = PluginState.Registered;
                    _logger?.LogInformation("插件已注册（延迟激活）：{PluginId}", manifest.Id);
                    continue;
                }

                if (manifest.ManifestVersion < PluginManifest.CurrentManifestVersion)
                {
                    _logger?.LogInformation(
                        "插件清单为 v1，按 onStartup 兼容加载：{PluginId}",
                        manifest.Id);
                }

                loadable.Add(handle);
            }

            var plan = BuildDependencyPlan(handles);
            foreach (var pair in plan.Errors)
            {
                if (TryGetHandle(pair.Key, out var handle) &&
                    handle.State is not (PluginState.Disabled or PluginState.Unloaded))
                {
                    Fault(handle, PluginErrorCodes.Dependency, pair.Value);
                }
            }

            foreach (var handle in plan.Ordered)
            {
                if (!loadable.Contains(handle) || handle.State == PluginState.Faulted)
                {
                    continue;
                }

                // 走同一把单飞门：模块内核可能同时请求同一插件的激活，
                // 两条路径必须共享一次加载，不能各自创建加载上下文。
                results.Add(await EnsureActiveAsync(handle, CancellationToken.None).ConfigureAwait(false));
            }

            foreach (var handle in handles)
            {
                if (!results.Any(result => string.Equals(result.PluginId, handle.Manifest.Id, StringComparison.Ordinal)))
                {
                    results.Add(Result(handle));
                }
            }

            lock (_gate)
            {
                _loaded = true;
                _loadTask = null;
            }

            RaiseChanged();
            return new PluginLoadReport(results);
        }
        catch
        {
            // 加载中途失败：把本次注册的句柄和拒绝项全部回滚，下次调用可以干净重试。
            await RollbackAsync(addedHandles).ConfigureAwait(false);
            lock (_gate)
            {
                foreach (var descriptor in addedInvalid)
                {
                    _invalid.Remove(descriptor);
                }

                _loadTask = null;
            }

            throw;
        }
    }

    private PluginLoadReport CreateReportLocked() =>
        new(_handles.Values
            .Select(handle => new PluginLoadResult(
                handle.Manifest.Id,
                handle.State == PluginState.Active,
                handle.State,
                handle.ErrorCode,
                handle.ErrorMessage))
            .ToArray());
}
