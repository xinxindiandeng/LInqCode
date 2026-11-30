using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.Connections;

public sealed partial class ConnectionRepository : IConnectionRepository
{
    // 改动：删除、清口令、载入时归一化、按 id 就地替换。归一化与替换必须同片——归一化后要回写。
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
}
