using System.Text.Json;
using System.Text.Json.Serialization;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Storage;

namespace LinqCode.Runtime.Connections;

public sealed partial class ConnectionRepository : IConnectionRepository
{
    // 导入导出：导出默认只留口令引用，导入时补建缺失的口令条目。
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
}
