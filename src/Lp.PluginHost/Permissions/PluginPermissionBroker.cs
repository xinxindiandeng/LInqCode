using System.Text.Json;
using System.Text.Json.Serialization;
using Lp.Abstractions.Plugins;
using Microsoft.Extensions.Logging;

namespace Lp.PluginHost.Permissions;

/// <summary>权限授予持久化；只记录插件 ID、权限位与征询时的版本。</summary>
internal sealed class PluginPermissionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly Dictionary<string, Grant> _grants = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly ILogger? _logger;

    public PluginPermissionStore(string stateRoot, ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(stateRoot);
        _logger = logger;
        _path = Path.Combine(stateRoot, "plugin-permissions.json");
        Load();
    }

    public PluginPermissions GetGranted(string pluginId)
    {
        lock (_gate)
        {
            return _grants.TryGetValue(pluginId, out var grant) ? grant.Permissions : PluginPermissions.None;
        }
    }

    public void SetGranted(string pluginId, string version, PluginPermissions permissions)
    {
        lock (_gate)
        {
            _grants[pluginId] = new Grant(version, permissions);
            Save();
        }
    }

    private void Load()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            var file = JsonSerializer.Deserialize<PermissionFile>(File.ReadAllText(_path), JsonOptions);
            if (file?.Grants is null)
            {
                return;
            }

            foreach (var pair in file.Grants)
            {
                _grants[pair.Key] = pair.Value;
            }
        }
        catch (JsonException)
        {
            // 状态文件损坏时视为无授权，下次加载重新征询。
        }
        catch (IOException)
        {
        }
    }

    private void Save()
    {
        // 写盘失败（磁盘满/权限/占用）不应阻断插件加载：内存授权已成立，落盘丢了
        // 大不了下次重新征询。与 Load 侧对齐，只记录不抛。
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            var file = new PermissionFile { Grants = new Dictionary<string, Grant>(_grants, StringComparer.Ordinal) };
            File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _logger?.LogWarning(ex, "插件授权状态写盘失败：{Path}", _path);
        }
    }

    private sealed class PermissionFile
    {
        public int Version { get; set; } = 1;

        public Dictionary<string, Grant>? Grants { get; set; }
    }

    private sealed class Grant
    {
        public Grant()
        {
        }

        public Grant(string version, PluginPermissions permissions)
        {
            PluginVersion = version;
            Permissions = permissions;
        }

        public string PluginVersion { get; set; } = string.Empty;

        [JsonConverter(typeof(JsonStringEnumConverter<PluginPermissions>))]
        public PluginPermissions Permissions { get; set; }
    }
}

/// <summary>权限征询：首次加载或权限集合变化时询问用户。</summary>
internal sealed class PluginPermissionBroker
{
    private readonly PluginHostOptions _options;
    private readonly PluginPermissionStore _store;
    private readonly ILogger? _logger;

    public PluginPermissionBroker(PluginHostOptions options, PluginPermissionStore store, ILogger? logger)
    {
        _options = options;
        _store = store;
        _logger = logger;
    }

    public async Task<PluginPermissions> RequestAsync(PluginManifest manifest, CancellationToken cancellationToken)
    {
        if (manifest.Permissions == PluginPermissions.None)
        {
            return PluginPermissions.None;
        }

        if (!_options.RequirePermissionConfirm)
        {
            _store.SetGranted(manifest.Id, manifest.Version, manifest.Permissions);
            return manifest.Permissions;
        }

        if (_store.GetGranted(manifest.Id) == manifest.Permissions)
        {
            return manifest.Permissions;
        }

        if (_options.PermissionPrompt is null)
        {
            _logger?.LogWarning("插件 {PluginId} 需要权限 {Permissions}，但未提供征询入口，已拒绝", manifest.Id, manifest.Permissions);
            return PluginPermissions.None;
        }

        var decision = await _options.PermissionPrompt
            .RequestAsync(new PluginPermissionRequest(manifest.Id, manifest.Name, manifest.Permissions), cancellationToken)
            .ConfigureAwait(false);

        switch (decision)
        {
            case PluginPermissionDecision.Allowed:
                _store.SetGranted(manifest.Id, manifest.Version, manifest.Permissions);
                return manifest.Permissions;
            case PluginPermissionDecision.AllowedForSession:
                return manifest.Permissions;
            default:
                _logger?.LogInformation("用户拒绝插件 {PluginId} 的权限请求", manifest.Id);
                return PluginPermissions.None;
        }
    }
}
