namespace LinqCode.Abstractions.Modules;

public sealed record ModuleGraphError(string ModuleId, string Code, string Message);

public sealed record ModuleGraphPlan(
    IReadOnlyList<string> Ordered,
    IReadOnlyList<ModuleGraphError> Errors);

/// <summary>只读依赖图；拓扑顺序按依赖优先，缺失必选依赖和循环都会进入 Errors。</summary>
public sealed class ModuleGraph
{
    private readonly IReadOnlyDictionary<string, ModuleDescriptor> _descriptors;

    public ModuleGraph(IEnumerable<ModuleDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);
        _descriptors = descriptors.ToDictionary(descriptor => descriptor.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<ModuleDescriptor> All => _descriptors.Values.ToArray();

    public ModuleDescriptor? Find(string moduleId) =>
        _descriptors.TryGetValue(moduleId, out var descriptor) ? descriptor : null;

    public IReadOnlyList<string> GetDependents(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        return _descriptors.Values
            .Where(descriptor => descriptor.Dependencies.Any(dependency =>
                string.Equals(dependency.Id, moduleId, StringComparison.Ordinal)))
            .Select(descriptor => descriptor.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();
    }

    public ModuleGraphPlan Build()
    {
        var errors = new Dictionary<string, ModuleGraphError>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<string>();

        foreach (var descriptor in _descriptors.Values.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            Visit(descriptor.Id, visited, visiting, errors, ordered);
        }

        return new ModuleGraphPlan(
            ordered.Where(id => !errors.ContainsKey(id)).ToArray(),
            errors.Values
                .OrderBy(error => error.ModuleId, StringComparer.Ordinal)
                .ToArray());
    }

    private void Visit(
        string moduleId,
        HashSet<string> visited,
        HashSet<string> visiting,
        Dictionary<string, ModuleGraphError> errors,
        List<string> ordered)
    {
        if (visited.Contains(moduleId) || errors.ContainsKey(moduleId))
        {
            return;
        }

        if (!_descriptors.TryGetValue(moduleId, out var descriptor))
        {
            return;
        }

        if (!visiting.Add(moduleId))
        {
            errors[moduleId] = new ModuleGraphError(
                moduleId,
                ModuleErrorCodes.DependencyCycle,
                $"模块依赖存在循环：{moduleId}");
            return;
        }

        foreach (var dependency in descriptor.Dependencies)
        {
            if (!_descriptors.TryGetValue(dependency.Id, out _))
            {
                if (dependency.Optional)
                {
                    continue;
                }

                errors[moduleId] = new ModuleGraphError(
                    moduleId,
                    ModuleErrorCodes.MissingDependency,
                    $"模块 {moduleId} 缺少必选依赖：{dependency.Id}");
                continue;
            }

            Visit(dependency.Id, visited, visiting, errors, ordered);
            if (errors.TryGetValue(dependency.Id, out var dependencyError) &&
                !errors.ContainsKey(moduleId))
            {
                errors[moduleId] = new ModuleGraphError(
                    moduleId,
                    dependencyError.Code,
                    $"依赖 {dependency.Id} 无法加载：{dependencyError.Message}");
            }
        }

        visiting.Remove(moduleId);
        if (!errors.ContainsKey(moduleId) && visited.Add(moduleId))
        {
            ordered.Add(moduleId);
        }
    }
}
