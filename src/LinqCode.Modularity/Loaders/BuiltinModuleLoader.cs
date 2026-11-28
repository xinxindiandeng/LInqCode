using LinqCode.Abstractions.Modules;

namespace LinqCode.Modularity.Loaders;

/// <summary>内置模块由组合根预先注册，首次激活时通过工厂创建。</summary>
public sealed class BuiltinModuleLoader : IModuleLoader
{
    private readonly IReadOnlyDictionary<string, ModuleRegistration> _registrations;
    private readonly IServiceProvider _services;

    public BuiltinModuleLoader(
        IReadOnlyList<ModuleRegistration> registrations,
        IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(registrations);
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _registrations = registrations.ToDictionary(
            registration => registration.Descriptor.Id,
            StringComparer.Ordinal);
    }

    public ModuleKind Kind => ModuleKind.Builtin;

    public ValueTask<IModule> LoadAsync(
        ModuleDescriptor descriptor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_registrations.TryGetValue(descriptor.Id, out var registration))
        {
            throw new ModuleException(
                ModuleErrorCodes.LoaderMissing,
                $"内置模块没有注册工厂：{descriptor.Id}");
        }

        var module = registration.Create(_services);
        if (!string.Equals(module.Descriptor.Id, descriptor.Id, StringComparison.Ordinal))
        {
            throw new ModuleException(
                ModuleErrorCodes.ContractMismatch,
                $"模块工厂返回的 id 不匹配：期望 {descriptor.Id}，实际 {module.Descriptor.Id}");
        }

        return ValueTask.FromResult(module);
    }

    public void Detach(string moduleId)
    {
    }
}
