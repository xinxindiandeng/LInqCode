namespace LinqCode.Abstractions.Modules;

/// <summary>
/// 默认的内存贡献表。内核与插件宿主共用一个实例，UI 只读这张表，
/// 因此“新增一类贡献点”不需要再给 UI 加旁路。
/// </summary>
public sealed class ContributionRegistry : IContributionRegistry
{
    private readonly Dictionary<string, List<RegisteredContribution>> _contributions =
        new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public void Register(string moduleId, ModuleContribution contribution, object? value = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        ArgumentNullException.ThrowIfNull(contribution);
        if (string.IsNullOrWhiteSpace(contribution.Point) || string.IsNullOrWhiteSpace(contribution.Id))
        {
            throw new ModuleException(
                ModuleErrorCodes.InvalidDescriptor,
                $"模块 {moduleId} 的贡献项缺少 point 或 id");
        }

        lock (_gate)
        {
            if (!_contributions.TryGetValue(contribution.Point, out var items))
            {
                items = new List<RegisteredContribution>();
                _contributions[contribution.Point] = items;
            }

            if (items.Any(item => string.Equals(
                    item.Contribution.Id,
                    contribution.Id,
                    StringComparison.Ordinal)))
            {
                throw new ModuleException(
                    ModuleErrorCodes.InvalidDescriptor,
                    $"贡献点 {contribution.Point} 的 id 重复：{contribution.Id}");
            }

            items.Add(new RegisteredContribution(moduleId, contribution, value));
        }
    }

    public void Replace(string moduleId, IReadOnlyList<RegisteredContribution> contributions)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        ArgumentNullException.ThrowIfNull(contributions);

        var incoming = new Dictionary<string, List<RegisteredContribution>>(StringComparer.Ordinal);
        foreach (var item in contributions)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (string.IsNullOrWhiteSpace(item.Contribution.Point) ||
                string.IsNullOrWhiteSpace(item.Contribution.Id))
            {
                throw new ModuleException(
                    ModuleErrorCodes.InvalidDescriptor,
                    $"模块 {moduleId} 的贡献项缺少 point 或 id");
            }

            if (!incoming.TryGetValue(item.Contribution.Point, out var list))
            {
                list = new List<RegisteredContribution>();
                incoming[item.Contribution.Point] = list;
            }

            if (list.Any(existing => string.Equals(
                    existing.Contribution.Id,
                    item.Contribution.Id,
                    StringComparison.Ordinal)))
            {
                throw new ModuleException(
                    ModuleErrorCodes.InvalidDescriptor,
                    $"贡献点 {item.Contribution.Point} 的 id 重复：{item.Contribution.Id}");
            }

            list.Add(new RegisteredContribution(moduleId, item.Contribution, item.Value));
        }

        lock (_gate)
        {
            // 先整体校验再落盘：中途抛出会让注册表只剩一半贡献。
            foreach (var pair in incoming)
            {
                if (!_contributions.TryGetValue(pair.Key, out var existing))
                {
                    continue;
                }

                foreach (var item in pair.Value)
                {
                    if (existing.Any(current =>
                            !string.Equals(current.ModuleId, moduleId, StringComparison.Ordinal) &&
                            string.Equals(current.Contribution.Id, item.Contribution.Id, StringComparison.Ordinal)))
                    {
                        throw new ModuleException(
                            ModuleErrorCodes.InvalidDescriptor,
                            $"贡献点 {pair.Key} 的 id 已被其他模块占用：{item.Contribution.Id}");
                    }
                }
            }

            foreach (var point in _contributions.Keys.ToArray())
            {
                var items = _contributions[point];
                items.RemoveAll(item => string.Equals(item.ModuleId, moduleId, StringComparison.Ordinal));
                if (items.Count == 0)
                {
                    _contributions.Remove(point);
                }
            }

            foreach (var pair in incoming)
            {
                _contributions[pair.Key] = pair.Value;
            }
        }
    }

    public IReadOnlyList<RegisteredContribution> ForPoint(string point)
    {
        ArgumentException.ThrowIfNullOrEmpty(point);
        lock (_gate)
        {
            return _contributions.TryGetValue(point, out var items)
                ? items
                    .OrderBy(item => item.Contribution.Id, StringComparer.Ordinal)
                    .ToArray()
                : Array.Empty<RegisteredContribution>();
        }
    }

    public IReadOnlyList<RegisteredContribution> Snapshot()
    {
        lock (_gate)
        {
            return _contributions.Values
                .SelectMany(items => items)
                .OrderBy(item => item.Contribution.Point, StringComparer.Ordinal)
                .ThenBy(item => item.Contribution.Id, StringComparer.Ordinal)
                .ToArray();
        }
    }

    public void Detach(string moduleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(moduleId);
        lock (_gate)
        {
            foreach (var point in _contributions.Keys.ToArray())
            {
                var items = _contributions[point];
                items.RemoveAll(item => string.Equals(item.ModuleId, moduleId, StringComparison.Ordinal));
                if (items.Count == 0)
                {
                    _contributions.Remove(point);
                }
            }
        }
    }
}
