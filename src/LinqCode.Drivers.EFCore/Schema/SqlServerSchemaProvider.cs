using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using Microsoft.Data.SqlClient;

namespace LinqCode.Drivers.EFCore.Schema;

/// <summary>SQL Server Schema：INFORMATION_SCHEMA，按需查询。</summary>
public sealed class SqlServerSchemaProvider : SchemaProviderBase
{
    public override string DriverId => SqlServerDriver.Id;

    protected override Type ConnectionType => typeof(SqlConnection);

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
                new SchemaNode("存储过程", SchemaNodeKind.Folder, Tag: new SchemaTag(SchemaTag.Procedures)),
                new SchemaNode("函数", SchemaNodeKind.Folder, Tag: new SchemaTag(SchemaTag.Functions)),
            ],
            SchemaTag.Tables => await QueryTablesAsync(connection, "BASE TABLE", SchemaNodeKind.Table, cancellationToken)
                .ConfigureAwait(false),
            SchemaTag.Views => await QueryTablesAsync(connection, "VIEW", SchemaNodeKind.View, cancellationToken)
                .ConfigureAwait(false),
            SchemaTag.Procedures => await QueryRoutinesAsync(connection, "PROCEDURE", SchemaNodeKind.StoredProcedure, cancellationToken)
                .ConfigureAwait(false),
            SchemaTag.Functions => await QueryRoutinesAsync(connection, "FUNCTION", SchemaNodeKind.Function, cancellationToken)
                .ConfigureAwait(false),
            SchemaTag.Columns => await QueryColumnsAsync(connection, tag.Schema!, tag.Name!, cancellationToken)
                .ConfigureAwait(false),
            _ => [],
        };
    }

    private async Task<IReadOnlyList<SchemaNode>> QueryTablesAsync(
        IConnectionInfo connectionInfo,
        string tableType,
        SchemaNodeKind kind,
        CancellationToken cancellationToken)
    {
        await using var connection = (SqlConnection)CreateConnection(connectionInfo);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TABLE_SCHEMA, TABLE_NAME
            FROM INFORMATION_SCHEMA.TABLES
            WHERE TABLE_TYPE = @type
            ORDER BY TABLE_SCHEMA, TABLE_NAME
            """;
        command.Parameters.AddWithValue("@type", tableType);

        var nodes = new List<SchemaNode>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var schema = reader.GetString(0);
            var name = reader.GetString(1);
            nodes.Add(new SchemaNode(
                $"{schema}.{name}",
                kind,
                Detail: schema,
                Path: schema,
                Tag: new SchemaTag(SchemaTag.Columns, name, schema)));
        }

        return nodes;
    }

    private async Task<IReadOnlyList<SchemaNode>> QueryRoutinesAsync(
        IConnectionInfo connectionInfo,
        string routineType,
        SchemaNodeKind kind,
        CancellationToken cancellationToken)
    {
        await using var connection = (SqlConnection)CreateConnection(connectionInfo);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ROUTINE_SCHEMA, ROUTINE_NAME
            FROM INFORMATION_SCHEMA.ROUTINES
            WHERE ROUTINE_TYPE = @type
            ORDER BY ROUTINE_SCHEMA, ROUTINE_NAME
            """;
        command.Parameters.AddWithValue("@type", routineType);

        var nodes = new List<SchemaNode>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var schema = reader.GetString(0);
            var name = reader.GetString(1);
            nodes.Add(new SchemaNode(
                $"{schema}.{name}",
                kind,
                Detail: schema,
                Path: schema));
        }

        return nodes;
    }

    private async Task<IReadOnlyList<SchemaNode>> QueryColumnsAsync(
        IConnectionInfo connectionInfo,
        string schema,
        string table,
        CancellationToken cancellationToken)
    {
        await using var connection = (SqlConnection)CreateConnection(connectionInfo);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE, CHARACTER_MAXIMUM_LENGTH
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table
            ORDER BY ORDINAL_POSITION
            """;
        command.Parameters.AddWithValue("@schema", schema);
        command.Parameters.AddWithValue("@table", table);

        var nodes = new List<SchemaNode>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var name = reader.GetString(0);
            var dataType = reader.GetString(1);
            var nullable = string.Equals(reader.GetString(2), "YES", StringComparison.OrdinalIgnoreCase);
            var detail = reader.IsDBNull(3)
                ? dataType
                : $"{dataType}({(reader.GetInt32(3) == -1 ? "max" : reader.GetInt32(3).ToString(System.Globalization.CultureInfo.InvariantCulture))})";

            nodes.Add(new SchemaNode(
                name,
                SchemaNodeKind.Column,
                Detail: detail,
                ToolTip: nullable ? $"{detail}, NULL" : $"{detail}, NOT NULL",
                Path: $"{schema}.{table}"));
        }

        return nodes;
    }
}
