using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LinqCode.Abstractions.Database;
using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore.Database;

public sealed partial class SqliteTableService : ITableDataService
{
    // 读数据：分页取行，需要 rowid 才能稳定排序，所以连接打开与分页查询同片。
    public async Task<TablePage> LoadRowsAsync(
        string connectionString,
        string tableName,
        int offset,
        int count,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var (schema, hasRowId) = await ReadSchemaAsync(connection, tableName, cancellationToken).ConfigureAwait(false);
        var total = await CountAsync(connection, schema.Name, cancellationToken).ConfigureAwait(false);

        var keyIndex = hasRowId ? -1 : KeyColumnIndex(schema);
        var select = new StringBuilder("SELECT ");
        if (hasRowId)
        {
            select.Append("rowid, ");
        }

        select.AppendJoin(", ", schema.Columns.Select(column => QuoteIdentifier(column.Name)));
        select.Append(" FROM ").Append(QuoteIdentifier(schema.Name))
            .Append(" ORDER BY ")
            .Append(hasRowId ? "rowid" : QuoteIdentifier(schema.Columns[keyIndex].Name))
            .Append(" LIMIT $count OFFSET $offset");

        var rows = new List<TableRowData>();
        await using var command = connection.CreateCommand();
        command.CommandText = select.ToString();
        command.Parameters.AddWithValue("$count", count);
        command.Parameters.AddWithValue("$offset", offset);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var values = new object?[schema.Columns.Count];
            for (var index = 0; index < values.Length; index++)
            {
                values[index] = Normalize(reader.GetValue(hasRowId ? index + 1 : index));
            }

            var key = hasRowId ? Normalize(reader.GetValue(0)) : values[keyIndex];
            rows.Add(new TableRowData(values, key));
        }

        return new TablePage(schema.Columns.Select(column => column.Name).ToArray(), rows, total, offset);
    }

    private static async Task<SqliteConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }
}