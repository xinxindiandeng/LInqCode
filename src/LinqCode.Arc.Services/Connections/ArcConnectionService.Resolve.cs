using System.Data.Common;
using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Drivers.EFCore;
using LinqCode.Drivers.EFCore.Database;
using LinqCode.Runtime.Connections;

namespace LinqCode.Arc.Services.Connections;

public sealed partial class ArcConnectionService
{
    // 解析：连接串 ↔ 查询连接 ↔ 连接信息。口令在 WithPassword 里拼，不要散到调用点。
    /// <summary>数据编辑需要真实连接串；密码只会出现在内存里。</summary>
    public async Task<string> ResolveConnectionStringAsync(
        ArcConnection connection,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(connection, cancellationToken).ConfigureAwait(false);
        return resolved.ConnectionString ?? string.Empty;
    }

    /// <summary>把仓库里的连接定义解析成执行快照（密码只会出现在内存里）。</summary>
    public Task<QueryConnection> ResolveAsync(ArcConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return ConnectionResolver.ResolveAsync(connection.Info, _secrets, cancellationToken);
    }

    /// <summary>
    /// Schema 提供方需要 <see cref="IConnectionInfo"/>；把密码从密钥库解析进内存副本，
    /// 让「展开表结构」也能连上需要密码的库。
    /// </summary>
    public async Task<ConnectionInfo> ResolveInfoAsync(
        ArcConnection connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var resolved = await ResolveAsync(connection, cancellationToken).ConfigureAwait(false);
        var info = connection.Info.Clone();
        info.ConnectionString = resolved.ConnectionString;
        info.PasswordRef = null;
        return info;
    }

    private static string WithPassword(string? connectionString, string password)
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
