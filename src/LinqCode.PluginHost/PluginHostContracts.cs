using LinqCode.Abstractions.Plugins;

namespace LinqCode.PluginHost;

/// <summary>宿主侧插件生命周期接口；UI 通过 IPluginManager 使用同一实现。</summary>
public interface IPluginHost
{
    IReadOnlyList<PluginDescriptor> Plugins { get; }

    Task<PluginLoadReport> LoadAllAsync(CancellationToken cancellationToken);

    Task<PluginLoadResult> LoadAsync(string pluginDirectory, CancellationToken cancellationToken);

    Task EnableAsync(string pluginId, CancellationToken cancellationToken);

    Task DisableAsync(string pluginId, CancellationToken cancellationToken);

    Task UnloadAsync(string pluginId, CancellationToken cancellationToken);
}

/// <summary>插件加载失败；Code 使用 PLG 段位。</summary>
public sealed class PluginLoadException : Exception
{
    public PluginLoadException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public PluginLoadException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}
