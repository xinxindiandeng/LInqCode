using LinqCode.Abstractions.Plugins;

namespace LinqCode.Arc.Tests;

/// <summary>
/// 插件宿主的测试替身：只实现 <see cref="IPluginManager"/> 的契约面。
/// </summary>
/// <remarks>
/// 为什么不用真的 <c>PluginHost</c>：它会扫目录、读清单、跨 AppDomain 加载程序集，
/// 而 <c>ArcPluginService</c> 关心的是「命令表变了没有、菜单跟着变没变、插件写回的文本落到哪」。
/// 用桩把这三件事钉住，插件宿主内部的加载逻辑由 LinqCode.PluginHost.Tests 负责。
/// </remarks>
internal sealed class StubPluginManager : IPluginManager
{
    private readonly List<PluginDescriptor> _plugins = [];
    private readonly List<PluginCommandDescriptor> _commands = [];

    public IReadOnlyList<PluginDescriptor> Plugins => _plugins;

    public IReadOnlyList<PluginCommandDescriptor> Commands => _commands;

    public IReadOnlyList<PluginDriverRegistration> Drivers => [];

    public event EventHandler? Changed;

    /// <summary>下一次 <see cref="LoadAllAsync"/> 的返回值；默认空报告。</summary>
    public PluginLoadReport Report { get; set; } = PluginLoadReport.Empty;

    /// <summary>让加载直接抛异常，验证「插件坏了前端仍能起来」。</summary>
    public Exception? LoadFailure { get; set; }

    /// <summary>最近一次执行收到的命令 ID 与调用现场。</summary>
    public string? LastCommandId { get; private set; }

    public PluginCommandInvocation? LastInvocation { get; private set; }

    /// <summary>注册一个已激活的插件（只影响计数，不触发加载）。</summary>
    public void AddPlugin(string id) => _plugins.Add(new PluginDescriptor(
        id,
        id,
        "1.0.0",
        "1.0",
        PluginCapabilities.Commands,
        PluginPermissions.None,
        PluginState.Active,
        ErrorCode: null,
        ErrorMessage: null));

    /// <summary>往命令表里加一条。<paramref name="displayName"/> 为空时菜单会退回 <c>TextKey</c>。</summary>
    public void AddCommand(
        string id,
        string textKey,
        string? displayName = null,
        bool isAvailable = true) =>
        _commands.Add(new PluginCommandDescriptor(id, "demo", textKey, DefaultGesture: null)
        {
            DisplayName = displayName,
            IsAvailable = isAvailable,
        });

    /// <summary>模拟宿主在启用/禁用/卸载后广播变化（宿主是在后台线程触发的，这里同步触发即可）。</summary>
    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public Task<PluginLoadReport> LoadAllAsync(CancellationToken cancellationToken) =>
        LoadFailure is { } failure ? Task.FromException<PluginLoadReport>(failure) : Task.FromResult(Report);

    public Task EnableAsync(string pluginId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisableAsync(string pluginId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task UnloadAsync(string pluginId, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ExecuteCommandAsync(
        string commandId,
        PluginCommandInvocation invocation,
        CancellationToken cancellationToken)
    {
        LastCommandId = commandId;
        LastInvocation = invocation;
        return Task.CompletedTask;
    }
}
