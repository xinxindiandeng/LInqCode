using System.Data.Common;
using LinqCode.Abstractions.Connections;

namespace LinqCode.Runtime.Connections;

/// <summary>把仓库中的连接定义解析为执行快照；密码只从平台密钥库取到内存。</summary>
public static class ConnectionResolver
{
    public static async Task<QueryConnection> ResolveAsync(
        ConnectionInfo connection,
        ISecretStore? secrets,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var connectionString = connection.ConnectionString ?? string.Empty;
        if (!string.IsNullOrEmpty(connection.PasswordRef)
            && connection.PasswordRef.StartsWith("secret://", StringComparison.OrdinalIgnoreCase))
        {
            var key = connection.PasswordRef["secret://".Length..];
            var secret = secrets is { IsAvailable: true }
                ? await secrets.GetAsync(key, cancellationToken).ConfigureAwait(false)
                : null;

            if (!string.IsNullOrEmpty(secret)
                && !ConnectionStringSecrets.ContainsPassword(connectionString))
            {
                connectionString = WithPassword(connectionString, secret);
            }
        }

        return new QueryConnection
        {
            Name = connection.Name,
            DriverId = connection.DriverId,
            ConnectionString = connectionString,
            AttachFile = connection.AttachFile,
        };
    }

    private static string WithPassword(string connectionString, string password)
    {
        var builder = new DbConnectionStringBuilder();
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            builder.ConnectionString = connectionString;
        }

        builder["Password"] = password;
        return builder.ConnectionString;
    }
}
