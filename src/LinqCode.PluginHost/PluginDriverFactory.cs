using LinqCode.Extensibility;

namespace LinqCode.PluginHost;

/// <summary>插件驱动工厂；组合根用它在插件处于 Active 时创建连接驱动实例。</summary>
public sealed record PluginDriverFactory(
    string Id,
    string Name,
    string PluginId,
    Func<DataContextDriver> Create);
