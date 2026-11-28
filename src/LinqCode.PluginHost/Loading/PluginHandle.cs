using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;

namespace LinqCode.PluginHost.Loading;

/// <summary>单个插件的运行时句柄；卸载时清空所有强引用以便 ALC 回收。</summary>
internal sealed class PluginHandle
{
    public PluginHandle(string directory, PluginManifest manifest)
    {
        Directory = directory;
        Manifest = manifest;
    }

    public string Directory { get; }

    public PluginManifest Manifest { get; }

    public PluginState State { get; set; } = PluginState.Discovered;

    public string? ErrorCode { get; set; }

    public string? ErrorMessage { get; set; }

    public PluginPermissions GrantedPermissions { get; set; }

    public PluginLoadContext? LoadContext { get; set; }

    public IPlugin? Plugin { get; set; }

    public PluginContext? Context { get; set; }

    /// <summary>进程插件的命名管道会话；assembly 插件为 null。</summary>
    public ProcessPluginSession? ProcessSession { get; set; }

    public WeakReference? Probe { get; set; }

    public int FailureCount { get; set; }

    public object ActivationGate { get; } = new();

    public Task<PluginLoadResult>? ActivationTask { get; set; }

    public void ClearReferences()
    {
        Plugin = null;
        Context = null;
        LoadContext = null;
        ProcessSession = null;
    }
}
