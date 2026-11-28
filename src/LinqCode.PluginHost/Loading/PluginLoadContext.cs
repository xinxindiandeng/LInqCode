using System.Reflection;
using System.Runtime.Loader;

namespace LinqCode.PluginHost.Loading;

/// <summary>
/// 每个插件独立可卸载上下文；契约程序集返回 null 回落到 Default ALC，保证类型身份一致。
/// </summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver? _resolver;
    private readonly string _pluginDirectory;

    public PluginLoadContext(string pluginId, string entryAssemblyPath)
        : base($"Plugin:{pluginId}", isCollectible: true)
    {
        _pluginDirectory = Path.GetDirectoryName(Path.GetFullPath(entryAssemblyPath))!;
        try
        {
            _resolver = new AssemblyDependencyResolver(entryAssemblyPath);
        }
        catch (InvalidOperationException)
        {
            // 缺少 deps.json 时退化为同目录探测。
            _resolver = null;
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is { } name && SharedContractPolicy.IsShared(name))
        {
            return null;
        }

        var path = _resolver?.ResolveAssemblyToPath(assemblyName);
        if (path is null && assemblyName.Name is { } probeName)
        {
            var candidate = Path.Combine(_pluginDirectory, probeName + ".dll");
            path = File.Exists(candidate) ? candidate : null;
        }

        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }
}
