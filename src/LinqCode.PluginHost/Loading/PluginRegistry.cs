using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;

namespace LinqCode.PluginHost.Loading;

/// <summary>宿主侧登记表：按插件记录驱动/渲染/命令/语言，卸载时整组移除。</summary>
internal sealed class PluginRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<string, RegisteredCommand> _commands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RegisteredDriver> _drivers =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string PluginId, IResultRenderer Renderer)> _renderers =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string PluginId, ILanguageProvider Provider)> _languages =
        new(StringComparer.Ordinal);

    public IReadOnlyList<PluginCommandDescriptor> Commands
    {
        get
        {
            lock (_gate)
            {
                return _commands.Values
                    .Select(entry => new PluginCommandDescriptor(
                        entry.Command.Id,
                        entry.PluginId,
                        entry.Command.TextKey,
                        entry.Command.DefaultGesture))
                    .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
                    .ToArray();
            }
        }
    }

    public IReadOnlyList<PluginDriverRegistration> Drivers
    {
        get
        {
            lock (_gate)
            {
                return _drivers
                    .Select(pair => new PluginDriverRegistration(pair.Key, pair.Value.Name, pair.Value.PluginId))
                    .ToArray();
            }
        }
    }

    /// <summary>驱动工厂快照；组合根据此把插件驱动并入连接类型列表。</summary>
    public IReadOnlyList<PluginDriverFactory> DriverFactories
    {
        get
        {
            lock (_gate)
            {
                return _drivers
                    .Select(pair => new PluginDriverFactory(
                        pair.Key,
                        pair.Value.Name,
                        pair.Value.PluginId,
                        pair.Value.Factory))
                    .ToArray();
            }
        }
    }

    public void AddDriver(string pluginId, string id, Func<DataContextDriver> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(factory);
        var name = factory().Name;
        lock (_gate)
        {
            if (_drivers.ContainsKey(id))
            {
                throw new PluginCapabilityException(PluginErrorCodes.Capability, $"数据上下文驱动重复注册：{id}");
            }

            _drivers[id] = new RegisteredDriver(pluginId, name, factory);
        }
    }

    public void AddRenderer(string pluginId, IResultRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        lock (_gate)
        {
            if (!_renderers.TryAdd(renderer.Id, (pluginId, renderer)))
            {
                throw new PluginCapabilityException(PluginErrorCodes.Capability, $"结果渲染器重复注册：{renderer.Id}");
            }
        }
    }

    public void AddLanguage(string pluginId, ILanguageProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_gate)
        {
            if (!_languages.TryAdd(provider.Id, (pluginId, provider)))
            {
                throw new PluginCapabilityException(PluginErrorCodes.Capability, $"语言提供者重复注册：{provider.Id}");
            }
        }
    }

    public void AddCommandProvider(string pluginId, ICommandProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var commands = provider.GetCommands().ToArray();
        lock (_gate)
        {
            foreach (var command in commands)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(command.Id);
                if (!_commands.TryAdd(command.Id, new RegisteredCommand(pluginId, command)))
                {
                    throw new PluginCapabilityException(PluginErrorCodes.Capability, $"插件命令 ID 重复：{command.Id}");
                }
            }
        }
    }

    public bool TryGetCommand(string commandId, out string pluginId, out PluginCommand command)
    {
        lock (_gate)
        {
            if (_commands.TryGetValue(commandId, out var entry))
            {
                pluginId = entry.PluginId;
                command = entry.Command;
                return true;
            }
        }

        pluginId = string.Empty;
        command = null!;
        return false;
    }

    public IReadOnlyList<string> GetCommandIds(string pluginId)
    {
        lock (_gate)
        {
            return _commands
                .Where(pair => string.Equals(pair.Value.PluginId, pluginId, StringComparison.Ordinal))
                .Select(pair => pair.Key)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
        }
    }

    public void RemovePlugin(string pluginId)
    {
        lock (_gate)
        {
            foreach (var id in _commands.Where(pair => pair.Value.PluginId == pluginId).Select(pair => pair.Key).ToArray())
            {
                _commands.Remove(id);
            }

            foreach (var id in _drivers.Where(pair => pair.Value.PluginId == pluginId).Select(pair => pair.Key).ToArray())
            {
                _drivers.Remove(id);
            }

            foreach (var id in _renderers.Where(pair => pair.Value.PluginId == pluginId).Select(pair => pair.Key).ToArray())
            {
                _renderers.Remove(id);
            }

            foreach (var id in _languages.Where(pair => pair.Value.PluginId == pluginId).Select(pair => pair.Key).ToArray())
            {
                _languages.Remove(id);
            }
        }
    }

    private sealed record RegisteredCommand(string PluginId, PluginCommand Command);

    private sealed record RegisteredDriver(string PluginId, string Name, Func<DataContextDriver> Factory);
}
