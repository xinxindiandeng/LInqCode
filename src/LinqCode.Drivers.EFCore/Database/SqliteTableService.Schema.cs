using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LinqCode.Abstractions.Database;
using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore.Database;

public sealed partial class SqliteTableService : ITableDataService
{
    // 结构：建/删/改名与 PRAGMA 读取。ReadSchema 的列信息决定编辑能力，KeyColumnIndex 又依赖它。
    public async Task CreateTableAsync(
        string connectionString,
        TableSchemaInfo schema,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ValidateTableName(schema.Name);
        if (schema.Columns.Count == 0)
        {
            throw new ArgumentException("至少需要一列。", nameof(schema));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in schema.Columns)
        {
            ValidateTableName(column.Name);
            if (!seen.Add(column.Name))
            {
                throw new ArgumentException($"列名重复：{column.Name}", nameof(schema));
            }
        }

        var primaryKeys = schema.Columns.Count(column => column.IsPrimaryKey);
        if (primaryKeys > 1)
        {
            throw new ArgumentException("只支持单列主键。", nameof(schema));
        }

        var definitions = schema.Columns.Select(column =>
        {
            var type = string.IsNullOrWhiteSpace(column.DataType) ? "TEXT" : column.DataType.Trim();
            if (!ColumnTypePattern().IsMatch(type))
            {
                throw new ArgumentException($"列类型包含非法字符：{type}", nameof(schema));
            }

            var definition = new StringBuilder(QuoteIdentifier(column.Name)).Append(' ').Append(type);
            if (column.IsPrimaryKey)
            {
                definition.Append(" PRIMARY KEY");
                if (column.IsAutoIncrement &&
                    string.Equals(type, "INTEGER", StringComparison.OrdinalIgnoreCase))
                {
                    definition.Append(" AUTOINCREMENT");
                }
            }
            else if (!column.IsNullable)
            {
                definition.Append(" NOT NULL");
            }

            return definition.ToString();
        });

        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"CREATE TABLE {QuoteIdentifier(schema.Name)} ({string.Join(", ", definitions)})";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DropTableAsync(
        string connectionString,
        string tableName,
        CancellationToken cancellationToken = default)
    {
        ValidateTableName(tableName);
        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE {QuoteIdentifier(tableName)}";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RenameTableAsync(
        string connectionString,
        string tableName,
        string newName,
        CancellationToken cancellationToken = default)
    {
        ValidateTableName(tableName);
        ValidateTableName(newName);
        if (string.Equals(tableName, newName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"ALTER TABLE {QuoteIdentifier(tableName)} RENAME TO {QuoteIdentifier(newName)}";
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(TableSchemaInfo Schema, bool HasRowId)> ReadSchemaAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        ValidateTableName(tableName);
        var columns = new List<TableColumnInfo>();

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = $"PRAGMA table_info({QuoteIdentifier(tableName)})";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var type = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                var notNull = !reader.IsDBNull(3) && reader.GetInt32(3) != 0;
                var primaryKey = !reader.IsDBNull(5) && reader.GetInt32(5) != 0;
                columns.Add(new TableColumnInfo(
                    reader.GetString(1),
                    type,
                    IsNullable: !notNull && !primaryKey,
                    IsPrimaryKey: primaryKey));
            }
        }

        if (columns.Count == 0)
        {
            throw new InvalidOperationException($"表不存在：{tableName}");
        }

        var hasRowId = await HasRowIdAsync(connection, tableName, cancellationToken).ConfigureAwait(false);
        var primaryKeyCount = columns.Count(column => column.IsPrimaryKey);
        var result = columns
            .Select(column => column with
            {
                IsAutoIncrement = hasRowId &&
                    primaryKeyCount == 1 &&
                    column.IsPrimaryKey &&
                    string.Equals(column.DataType, "INTEGER", StringComparison.OrdinalIgnoreCase),
            })
            .ToArray();

        var editable = hasRowId || primaryKeyCount == 1;
        return (new TableSchemaInfo(tableName, result, editable), hasRowId);
    }

    private static async Task<bool> HasRowIdAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT rowid FROM {QuoteIdentifier(tableName)} LIMIT 0";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SqliteException)
        {
            // WITHOUT ROWID 表没有隐藏 rowid，只能依赖主键。
            return false;
        }
    }

    private static async Task<int> CountAsync(
        SqliteConnection connection,
        string tableName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {QuoteIdentifier(tableName)}";
        var raw = Convert.ToInt64(
            await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
            CultureInfo.InvariantCulture);
        return (int)Math.Min(raw, int.MaxValue);
    }

    private static int KeyColumnIndex(TableSchemaInfo schema)
    {
        var index = -1;
        for (var candidate = 0; candidate < schema.Columns.Count; candidate++)
        {
            if (schema.Columns[candidate].IsPrimaryKey)
            {
                index = candidate;
                break;
            }
        }

        return index >= 0
            ? index
            : throw new InvalidOperationException($"表 {schema.Name} 没有可用于定位行的主键。");
    }
}