using LinqCode.Abstractions.Modules;
using LinqCode.UI.Shell;
using Microsoft.Extensions.DependencyInjection;
using PluginHostImpl = LinqCode.PluginHost.PluginHost;

namespace LinqCode.App.Composition;

/// <summary>组合根产物：容器、主窗口和启动期后台任务入口。</summary>
public sealed class AppComposition : IDisposable, IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private bool _disposed;

    public AppComposition(ServiceProvider services, AppSettingsSession settings)
    {
        _services = services;
        Settings = settings;
        ViewModel = services.GetRequiredService<MainViewModel>();
        Window = services.GetRequiredService<MainWindow>();
        PluginHost = services.GetRequiredService<PluginHostImpl>();
        ModuleManager = services.GetRequiredService<IModuleManager>();
    }

    public AppSettingsSession Settings { get; }

    public MainViewModel ViewModel { get; }

    public MainWindow Window { get; }

    public PluginHostImpl PluginHost { get; }

    public IModuleManager ModuleManager { get; }

    /// <summary>
    /// 启动期唯一入口：先让插件宿主登记/加载，再由模块内核推进插件模块状态。
    /// 两个入口并发会争抢同一插件的加载上下文，这里串行化并由宿主单飞兜底。
    /// </summary>
    public async Task StartBackgroundAsync(CancellationToken cancellationToken)
    {
        await PluginHost.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        await ModuleManager.ActivateStartupAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 正常关闭路径：AI/MCP 等服务只实现 IAsyncDisposable，必须异步释放，
    /// 否则 <see cref="ServiceProvider.Dispose"/> 会抛 InvalidOperationException。
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _services.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>兜底路径（如异常退出）：在后台线程异步释放，避免同步阻塞 UI 线程造成死锁。</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            Task.Run(async () => await _services.DisposeAsync().ConfigureAwait(false))
                .Wait(TimeSpan.FromSeconds(5));
        }
        catch (Exception)
        {
            // 退出阶段不再把释放异常升级成用户可见错误。
        }
    }
}
