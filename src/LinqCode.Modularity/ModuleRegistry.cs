using LinqCode.Abstractions.Modules;

namespace LinqCode.Modularity;

public sealed class ModuleRegistry : IModuleRegistry
{
    private readonly Dictionary<string, ModuleDescriptor> _descriptors = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public ModuleRegistry(IEnumerable<ModuleDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        foreach (var descriptor in descriptors)
        {
            Register(descriptor);
        }
    }

    public IReadOnlyList<ModuleDescriptor> All
    {
        get
        {
            lock (_gate)
            {
                return _descriptors.Values
                    .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
                    .ToArray();
            }
        }
    }

    public ModuleDescriptor? Find(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            return _descriptors.GetValueOrDefault(moduleId);
        }
    }

    public void Register(ModuleDescriptor descriptor)
    {
        ModuleValidator.Validate(descriptor);

        lock (_gate)
        {
            if (!_descriptors.TryAdd(descriptor.Id, descriptor))
            {
                throw new ModuleException(
                    ModuleErrorCodes.InvalidDescriptor,
                    $"模块 id 重复：{descriptor.Id}");
            }
        }
    }
}
