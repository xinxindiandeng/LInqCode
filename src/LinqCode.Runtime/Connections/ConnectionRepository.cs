using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.Connections;

/// <summary>connections.json 的读写。明文密码在落盘前移入平台密钥库，导出默认脱敏。</summary>
public sealed class ConnectionRepository : IConnectionRepository
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions ExportOptions = new(AtomicFile.JsonOptions)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;
    private readonly ISecretStore _secrets;
    private readonly List<ConnectionInfo> _connections = [];
    private readonly List<string> _warnings = [];

    public ConnectionRepository(string path, ISecretStore secrets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(secrets);
        _path = Path.GetFullPath(path);
        _secrets = secrets;
    }

    public IReadOnlyList<ConnectionInfo> Connections => _connections;

    public IReadOnlyList<string> LastWarnings => _warnings;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        _connections.Clear();
        _warnings.Clear();

        if (!File.Exists(_path))
        {
            return;
        }

        ConnectionFile? file;
        try
        {
            file = JsonSerializer.Deserialize<ConnectionFile>(AtomicFile.ReadAllText(_path), AtomicFile.JsonOptions);
        }
        catch (JsonException)
        {
            AtomicFile.Backup(_path, "corrupt");
            _warnings.Add("连接仓库损坏，已备份并以空仓库启动。");
            return;
        }
        catch (IOException ex)
        {
            _warnings.Add($"读取连接仓库失败：{ex.Message}");
            return;
        }

        if (file?.Connections is null)
        {
            return;
        }

        if (file.Version > CurrentVersion)
        {
            AtomicFile.Backup(_path, "version");
            _warnings.Add($"连接仓库版本 {file.Version} 高于应用支持的 {CurrentVersion}，已备份并以空仓库启动。");
            return;
        }

        var changed = false;
        foreach (var item in file.Connections)
        {
            if (item is null || item.Id == Guid.Empty)
            {
                continue;
            }

            changed |= await NormalizeAsync(item, cancellationToken).ConfigureAwait(false);
            Replace(item);
        }

        if (changed)
        {
            Persist();
        }
    }

    public async Task SaveAsync(
        ConnectionInfo connection,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrWhiteSpace(connection.Name))
        {
            throw new ArgumentException("连接名不能为空。", nameof(connection));
        }

        if (string.IsNullOrWhiteSpace(connection.DriverId))
        {
            throw new ArgumentException("必须指定驱动。", nameof(connection));
        }

        cancellationToken.ThrowIfCancellationRequested();

        var stored = connection.Clone();
        string? secret = string.IsNullOrEmpty(password) ? null : password;

        if (ConnectionStringSecrets.TryExtract(stored.ConnectionString, out var sanitized, out var embedded))
        {
            stored.ConnectionString = string.IsNullOrEmpty(sanitized) ? null : sanitized;
            if (!string.IsNullOrEmpty(embedded))
            {
                secret = embedded;
            }
        }

        if (!string.IsNullOrEmpty(secret))
        {
            if (!_secrets.IsAvailable)
            {
                throw new SecretStoreUnavailableException();
            }

            var key = KeyFor(stored.Id);
            await _secrets.SetAsync(key, secret, cancellationToken).ConfigureAwait(false);
            stored.PasswordRef = SecretRef(key);
        }
        else if (!string.IsNullOrEmpty(stored.PasswordRef)
                 && !stored.PasswordRef.StartsWith("secret://", StringComparison.OrdinalIgnoreCase))
        {
            _warnings.Add($"连接“{stored.Name}”的 passwordRef 不是 secret:// 引用，已清除。");
            stored.PasswordRef = null;
        }

        Replace(stored);
        Persist();

        connection.ConnectionString = stored.ConnectionString;
        connection.PasswordRef = stored.PasswordRef;
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var index = _connections.FindIndex(connection => connection.Id == id);
        if (index < 0)
        {
            return;
        }

        var removed = _connections[index];
        _connections.RemoveAt(index);
        Persist();

        if (!_secrets.IsAvailable)
        {
            return;
        }

        await _secrets.DeleteAsync(KeyFor(id), cancellationToken).ConfigureAwait(false);
        if (removed.PasswordRef is { } reference
            && reference.StartsWith("secret://", StringComparison.OrdinalIgnoreCase))
        {
            var key = reference["secret://".Length..];
            if (!string.Equals(key, KeyFor(id), StringComparison.Ordinal))
            {
                await _secrets.DeleteAsync(key, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task ClearPasswordAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var connection = _connections.FirstOrDefault(item => item.Id == id);
        if (connection is null || string.IsNullOrEmpty(connection.PasswordRef))
        {
            return;
        }

        var reference = connection.PasswordRef;
        connection.PasswordRef = null;
        Persist();

        if (!_secrets.IsAvailable)
        {
            return;
        }

        await _secrets.DeleteAsync(KeyFor(id), cancellationToken).ConfigureAwait(false);
        if (reference.StartsWith("secret://", StringComparison.OrdinalIgnoreCase))
        {
            var key = reference["secret://".Length..];
            if (!string.Equals(key, KeyFor(id), StringComparison.Ordinal))
            {
                await _secrets.DeleteAsync(key, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public ConnectionInfo? FindById(Guid id) =>
        _connections.FirstOrDefault(connection => connection.Id == id);

    public ConnectionInfo? FindByName(string name) =>
        _connections.FirstOrDefault(connection => string.Equals(connection.Name, name, StringComparison.OrdinalIgnoreCase));

    public string Export(bool includeSecretReferences = false)
    {
        var exported = _connections.Select(connection =>
        {
            var clone = connection.Clone();
            if (ConnectionStringSecrets.TryExtract(clone.ConnectionString, out var sanitized, out _))
            {
                clone.ConnectionString = string.IsNullOrEmpty(sanitized) ? null : sanitized;
            }

            if (!includeSecretReferences)
            {
                clone.PasswordRef = null;
            }

            return clone;
        }).ToList();

        return JsonSerializer.Serialize(
            new ConnectionFile { Version = CurrentVersion, Connections = exported },
            ExportOptions);
    }

    public async Task ImportAsync(string json, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        ConnectionFile? file;
        try
        {
            file = JsonSerializer.Deserialize<ConnectionFile>(json, AtomicFile.JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("连接仓库 JSON 无效。", ex);
        }

        if (file?.Connections is null)
        {
            return;
        }

        foreach (var item in file.Connections)
        {
            if (item is null || item.Id == Guid.Empty)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            await NormalizeAsync(item, cancellationToken).ConfigureAwait(false);
            Replace(item);
        }

        Persist();
    }

    private async Task<bool> NormalizeAsync(ConnectionInfo connection, CancellationToken cancellationToken)
    {
        var changed = false;

        if (ConnectionStringSecrets.TryExtract(connection.ConnectionString, out var sanitized, out var password))
        {
            connection.ConnectionString = string.IsNullOrEmpty(sanitized) ? null : sanitized;
            changed = true;

            if (!string.IsNullOrEmpty(password))
            {
                if (_secrets.IsAvailable)
                {
                    var key = KeyFor(connection.Id);
                    await _secrets.SetAsync(key, password, cancellationToken).ConfigureAwait(false);
                    connection.PasswordRef = SecretRef(key);
                }
                else
                {
                    _warnings.Add($"连接“{connection.Name}”含明文密码，但密钥库不可用，已移除密码；请重新输入。");
                }
            }
        }

        if (!string.IsNullOrEmpty(connection.PasswordRef)
            && !connection.PasswordRef.StartsWith("secret://", StringComparison.OrdinalIgnoreCase))
        {
            _warnings.Add($"连接“{connection.Name}”的 passwordRef 不是 secret:// 引用，已清除。");
            connection.PasswordRef = null;
            changed = true;
        }

        return changed;
    }

    private void Replace(ConnectionInfo connection)
    {
        var index = _connections.FindIndex(existing => existing.Id == connection.Id);
        if (index >= 0)
        {
            _connections[index] = connection;
        }
        else
        {
            _connections.Add(connection);
        }
    }

    private void Persist()
    {
        var json = JsonSerializer.Serialize(
            new ConnectionFile { Version = CurrentVersion, Connections = _connections.ToList() },
            AtomicFile.JsonOptions);
        AtomicFile.WriteAllText(_path, json);
    }

    private static string KeyFor(Guid id) => "conn/" + id.ToString("D");

    private static string SecretRef(string key) => "secret://" + key;

    private sealed class ConnectionFile
    {
        public int Version { get; set; } = CurrentVersion;

        public List<ConnectionInfo> Connections { get; set; } = [];
    }
}
