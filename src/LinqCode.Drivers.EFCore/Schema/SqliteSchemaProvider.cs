using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore.Schema;

/// <summary>SQLite Schema：sqlite_master + PRAGMA table_info，按需查询。</summary>
public sealed class SqliteSchemaProvider : SchemaProviderBase
{
    public override string DriverId => SqliteDriver.Id;

    protected override Type ConnectionType => typeof(SqliteConnection);

    private protected override async Task<IReadOnlyList<SchemaNode>> GetChildrenCoreAsync(
        IConnectionInfo connection,
        SchemaTag tag,
        CancellationToken cancellationToken)
    {
        return tag.Kind switch
        {
            SchemaTag.Root =>
            [
                new SchemaNode("表", SchemaNodeKind.Folder, Tag: new SchemaTag(SchemaTag.Tables)),
                new SchemaNode("视图", SchemaNodeKind.Folder, Tag: new SchemaTag(SchemaTag.Views)),
            ],
            SchemaTag.Tables => await QueryObjectsAsync(connection, "table", SchemaNodeKind.Table, cancellationToken)
                .ConfigureAwait(false),
            SchemaTag.Views => await QueryObjectsAsync(connection, "view", SchemaNodeKind.View, cancellationToken)
                .ConfigureAwait(false),
            SchemaTag.Columns => await QueryColumnsAsync(connection, tag.Name!, cancellationToken)
                .ConfigureAwait(false),
            _ => [],
        };
    }

    private async Task<IReadOnlyList<SchemaNode>> QueryObjectsAsync(
        IConnectionInfo connectionInfo,
        string objectType,
        SchemaNodeKind kind,
        CancellationToken cancellationToken)
    {
        await using var connection = (SqliteConnection)CreateConnection(connectionInfo);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name FROM sqlite_master WHERE type = $type AND name NOT LIKE 'sqlite_%' ORDER BY name";
        command.Parameters.AddWithValue("$type", objectType);

        var nodes = new List<SchemaNode>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            nodes.Add(new SchemaNode(
                name,
                kind,
                Detail: objectType,
                Tag: new SchemaTag(SchemaTag.Columns, name)));
        }

        return nodes;
    }

    private async Task<IReadOnlyList<SchemaNode>> QueryColumnsAsync(
        IConnectionInfo connectionInfo,
        string table,
        CancellationToken cancellationToken)
    {
        await using var connection = (SqliteConnection)CreateConnection(connectionInfo);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({QuoteIdentifier(table)})";

        var nodes = new List<SchemaNode>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(1);
            var type = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            var notNull = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
            var primaryKey = !reader.IsDBNull(5) && reader.GetInt32(5) != 0;

            var flags = new List<string>();
            if (primaryKey)
            {
                flags.Add("PK");
            }

            if (notNull)
            {
                flags.Add("NOT NULL");
            }

            nodes.Add(new SchemaNode(
                name,
                SchemaNodeKind.Column,
                Detail: type,
                ToolTip: flags.Count == 0 ? type : $"{type} ({string.Join(", ", flags)})",
                Path: table));
        }

        return nodes;
    }

    private static string QuoteIdentifier(string identifier) =>
        "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
