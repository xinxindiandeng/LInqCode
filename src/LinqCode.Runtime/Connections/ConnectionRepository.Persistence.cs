using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.Connections;

public sealed partial class ConnectionRepository : IConnectionRepository
{
    // 落盘：Load/Save 与内部 Persist 共用同一个文件模型；口令走 ISecretStore，不写进 JSON。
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

    private void Persist()
    {
        var json = JsonSerializer.Serialize(
            new ConnectionFile { Version = CurrentVersion, Connections = _connections.ToList() },
            AtomicFile.JsonOptions);
        AtomicFile.WriteAllText(_path, json);
    }
}
