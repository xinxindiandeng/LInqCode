using System.Data.Common;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;

namespace LinqCode.Drivers.EFCore.Schema;

internal sealed record SchemaTag(string Kind, string? Name = null, string? Schema = null)
{
    public const string Root = "root";
    public const string Tables = "tables";
    public const string Views = "views";
    public const string Procedures = "procedures";
    public const string Functions = "functions";
    public const string Columns = "columns";
}

/// <summary>Schema 懒加载基类：只展开节点时才打开连接。</summary>
public abstract class SchemaProviderBase : ISchemaProvider
{
    public abstract string DriverId { get; }

    protected abstract Type ConnectionType { get; }

    public bool CanHandle(IConnectionInfo connection) =>
        string.Equals(connection.DriverId, DriverId, StringComparison.OrdinalIgnoreCase);

    public virtual Task<IReadOnlyList<SchemaNode>> GetRootAsync(
        IConnectionInfo connection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var description = Describe(connection);
        IReadOnlyList<SchemaNode> nodes =
        [
            new SchemaNode(
                string.IsNullOrWhiteSpace(connection.Name) ? "Connection" : connection.Name,
                SchemaNodeKind.Connection,
                Detail: description,
                ToolTip: description,
                Tag: new SchemaTag(SchemaTag.Root)),
        ];
        return Task.FromResult(nodes);
    }

    public Task<IReadOnlyList<SchemaNode>> GetChildrenAsync(
        IConnectionInfo connection,
        SchemaNode node,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(node);

        return node.Tag is SchemaTag tag
            ? GetChildrenCoreAsync(connection, tag, cancellationToken)
            : Task.FromResult<IReadOnlyList<SchemaNode>>([]);
    }

    private protected abstract Task<IReadOnlyList<SchemaNode>> GetChildrenCoreAsync(
        IConnectionInfo connection,
        SchemaTag tag,
        CancellationToken cancellationToken);

    protected DbConnection CreateConnection(IConnectionInfo connection) =>
        ConnectionFactory.Create(connection, ConnectionType);

    protected virtual string Describe(IConnectionInfo connection)
    {
        var builder = new DbConnectionStringBuilder();
        if (!string.IsNullOrWhiteSpace(connection.ConnectionString))
        {
            builder.ConnectionString = connection.ConnectionString;
        }

        var source = FirstValue(builder, "Data Source", "Server")
            ?? connection.AttachFile
            ?? string.Empty;
        var database = FirstValue(builder, "Initial Catalog", "Database");
        return string.IsNullOrEmpty(database) ? source : $"{source} / {database}";
    }

    protected static string? FirstValue(DbConnectionStringBuilder builder, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (builder.TryGetValue(key, out var value) && value is not null)
            {
                return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return null;
    }
}
