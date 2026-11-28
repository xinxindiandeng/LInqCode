using LinqCode.Abstractions.Modules;

namespace LinqCode.PluginHost.Modules;

/// <summary>
/// 插件模块加载器：内核按 <see cref="ModuleKind.Plugin"/> 分派到这里。
/// 只构造适配器，真正的程序集加载发生在 <see cref="IModule.InitializeAsync"/>。
/// </summary>
public sealed class PluginModuleLoader : IModuleLoader
{
    private readonly IPluginActivationSurface _host;

    public PluginModuleLoader(IPluginActivationSurface host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    public ModuleKind Kind => ModuleKind.Plugin;

    public ValueTask<IModule> LoadAsync(
        ModuleDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        cancellationToken.ThrowIfCancellationRequested();
        if (descriptor.Kind != ModuleKind.Plugin)
        {
            throw new ModuleException(
                ModuleErrorCodes.ContractMismatch,
                $"插件加载器不接受 {descriptor.Kind} 模块：{descriptor.Id}");
        }

        return ValueTask.FromResult<IModule>(new PluginModuleAdapter(descriptor, _host));
    }

    /// <summary>挂起已在 <see cref="IModule.ShutdownAsync"/> 里完成，这里没有额外资源要放。</summary>
    public void Detach(string moduleId)
    {
    }
}
