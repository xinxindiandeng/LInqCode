namespace LinqCode.Abstractions.Plugins;

/// <summary>插件能力标志；插件作者契约在 LinqCode.Extensibility，本枚举由宿主与 UI 共用。</summary>
[Flags]
public enum PluginCapabilities
{
    None = 0,
    DataContextDriver = 1 << 0,
    ResultRenderer = 1 << 1,
    Commands = 1 << 2,
    Language = 1 << 3,
}

/// <summary>插件声明的资源访问权限；未声明即无权限。</summary>
[Flags]
public enum PluginPermissions
{
    None = 0,
    FileRead = 1 << 0,
    FileWrite = 1 << 1,
    Network = 1 << 2,
    Process = 1 << 3,
    Clipboard = 1 << 4,
}

/// <summary>插件生命周期状态；与《插件规范》§6 一致。</summary>
public enum PluginState
{
    Discovered,
    Rejected,
    Registered,
    Loaded,
    Active,
    Faulted,
    Disabled,
    Unloaded,
}

/// <summary>宿主对外暴露的插件快照，UI 只依赖本类型。</summary>
public sealed record PluginDescriptor(
    string Id,
    string Name,
    string Version,
    string ApiVersion,
    PluginCapabilities Capabilities,
    PluginPermissions Permissions,
    PluginState State,
    string? ErrorCode,
    string? ErrorMessage)
{
    public bool IsActive => State == PluginState.Active;

    public bool CanEnable => State is PluginState.Faulted or PluginState.Disabled;

    public bool CanDisable => State is PluginState.Active or PluginState.Registered;

    public bool CanUnload => State is PluginState.Active or PluginState.Faulted or PluginState.Disabled or PluginState.Registered;
}

public sealed record PluginLoadResult(
    string PluginId,
    bool Success,
    PluginState State,
    string? ErrorCode,
    string? ErrorMessage)
{
    /// <summary>失败时对应的错误报告 ID；未接入诊断或属于预期取消时为 null。</summary>
    public string? ReportId { get; init; }
}

public sealed record PluginLoadReport(IReadOnlyList<PluginLoadResult> Results)
{
    public static PluginLoadReport Empty { get; } = new(Array.Empty<PluginLoadResult>());
}

/// <summary>注册到宿主的插件命令描述；显示文本走本地化键。</summary>
public sealed record PluginCommandDescriptor(
    string Id,
    string PluginId,
    string TextKey,
    string? DefaultGesture)
{
    /// <summary>
    /// 清单里写的字面名称；本地化键在宿主资源里找不到时用它兜底，
    /// 否则菜单会直接显示 <c>Plugin.Foo.Hello</c> 这样的键名。
    /// </summary>
    public string? DisplayName { get; init; }

    /// <summary>插件处于可激活状态时为 true；禁用/故障插件仍保留菜单项但置灰。</summary>
    public bool IsAvailable { get; init; } = true;
}

/// <summary>执行插件命令时由宿主提供的当前脚本快照与替换入口。</summary>
public sealed record PluginCommandInvocation(
    string? CurrentFilePath,
    string? CurrentScriptText,
    Func<string, CancellationToken, Task> ReplaceScriptTextAsync);

/// <summary>插件声明的数据上下文驱动，App 组合根用它合并连接类型列表。</summary>
public sealed record PluginDriverRegistration(string Id, string Name, string PluginId);

public sealed record PluginPermissionRequest(
    string PluginId,
    string PluginName,
    PluginPermissions Permissions);

public enum PluginPermissionDecision
{
    Denied,
    Allowed,
    AllowedForSession,
}

/// <summary>权限征询入口；由 UI 实现并注入，宿主不直接弹窗。</summary>
public interface IPluginPermissionPrompt
{
    Task<PluginPermissionDecision> RequestAsync(
        PluginPermissionRequest request,
        CancellationToken cancellationToken);
}

/// <summary>UI 与组合根使用的插件管理门面；实现位于 LinqCode.PluginHost。</summary>
public interface IPluginManager
{
    IReadOnlyList<PluginDescriptor> Plugins { get; }

    IReadOnlyList<PluginCommandDescriptor> Commands { get; }

    IReadOnlyList<PluginDriverRegistration> Drivers { get; }

    event EventHandler? Changed;

    Task<PluginLoadReport> LoadAllAsync(CancellationToken cancellationToken);

    Task EnableAsync(string pluginId, CancellationToken cancellationToken);

    Task DisableAsync(string pluginId, CancellationToken cancellationToken);

    Task UnloadAsync(string pluginId, CancellationToken cancellationToken);

    Task ExecuteCommandAsync(
        string commandId,
        PluginCommandInvocation invocation,
        CancellationToken cancellationToken);
}
