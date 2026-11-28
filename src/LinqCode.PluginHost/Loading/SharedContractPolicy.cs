namespace LinqCode.PluginHost.Loading;

/// <summary>插件 ALC 的共享契约白名单；契约程序集始终回落到宿主默认上下文。</summary>
public static class SharedContractPolicy
{
    private static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase)
    {
        "LinqCode.Core",
        "LinqCode.Abstractions",
        "LinqCode.Extensibility",
        "LinqCode.Protocol",
        "LinqCode.Diagnostics",
        "Microsoft.Extensions.Logging.Abstractions",
    };

    public static IReadOnlyCollection<string> AssemblyNames { get; } = Shared.Order(StringComparer.Ordinal).ToArray();

    public static bool IsShared(string assemblyName) =>
        !string.IsNullOrEmpty(assemblyName) && Shared.Contains(assemblyName);
}
