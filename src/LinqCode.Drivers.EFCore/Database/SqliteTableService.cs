using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LinqCode.Abstractions.Database;
using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore.Database;

/// <summary>
/// SQLite 表级维护：所有标识符都按双引号转义，值一律走参数，
/// 只有用户显式输入的列类型会拼接进 DDL，并按白名单字符校验。
/// </summary>
public sealed partial class SqliteTableService : ITableDataService
{
    public string DriverId => SqliteDriver.Id;

    public async Task<IReadOnlyList<TableSchemaInfo>> GetTablesAsync(
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var names = new List<string>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                names.Add(reader.GetString(0));
            }
        }

        var tables = new List<TableSchemaInfo>(names.Count);
        foreach (var name in names)
        {
            var (schema, _) = await ReadSchemaAsync(connection, name, cancellationToken).ConfigureAwait(false);
            tables.Add(schema);
        }

        return tables;
    }

    public async Task<TableSchemaInfo> GetTableAsync(
        string connectionString,
        string tableName,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var (schema, _) = await ReadSchemaAsync(connection, tableName, cancellationToken).ConfigureAwait(false);
        return schema;
    }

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

    public async Task InsertRowAsync(
        string connectionString,
        string tableName,
        IReadOnlyList<object?> values,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var (schema, _) = await ReadSchemaAsync(connection, tableName, cancellationToken).ConfigureAwait(false);
        RequireValueCount(schema, values);

        var columns = schema.Columns
            .Select((column, index) => (column, value: values[index]))
            .Where(item => !IsAutoKey(item.column, item.value))
            .ToList();

        EnsureRequiredValues(columns);

        var insert = new StringBuilder("INSERT INTO ").Append(QuoteIdentifier(schema.Name)).Append(" (");
        insert.AppendJoin(", ", columns.Select(item => QuoteIdentifier(item.column.Name)));
        insert.Append(") VALUES (");
        insert.AppendJoin(", ", columns.Select((_, index) => "$p" + index));
        insert.Append(')');

        await using var command = connection.CreateCommand();
        command.CommandText = insert.ToString();
        for (var index = 0; index < columns.Count; index++)
        {
            command.Parameters.AddWithValue("$p" + index, ToDbValue(columns[index].value, columns[index].column));
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateRowAsync(
        string connectionString,
        string tableName,
        object? key,
        IReadOnlyList<object?> values,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var (schema, hasRowId) = await ReadSchemaAsync(connection, tableName, cancellationToken).ConfigureAwait(false);
        RequireEditable(schema);
        RequireValueCount(schema, values);

        if (key is null)
        {
            throw new InvalidOperationException("该行缺少定位键，无法保存。");
        }

        var keyName = hasRowId ? "rowid" : schema.Columns[KeyColumnIndex(schema)].Name;
        var update = new StringBuilder("UPDATE ").Append(QuoteIdentifier(schema.Name)).Append(" SET ");
        update.AppendJoin(", ", schema.Columns.Select((column, index) =>
            $"{QuoteIdentifier(column.Name)} = $p{index}"));
        update.Append(" WHERE ").Append(hasRowId ? "rowid" : QuoteIdentifier(keyName)).Append(" = $key");

        await using var command = connection.CreateCommand();
        command.CommandText = update.ToString();
        for (var index = 0; index < schema.Columns.Count; index++)
        {
            command.Parameters.AddWithValue("$p" + index, ToDbValue(values[index], schema.Columns[index]));
        }

        command.Parameters.AddWithValue("$key", key);

        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected == 0)
        {
            throw new InvalidOperationException("目标行已不存在，可能已被其他窗口删除。");
        }
    }

    public async Task DeleteRowAsync(
        string connectionString,
        string tableName,
        object? key,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(connectionString, cancellationToken).ConfigureAwait(false);
        var (schema, hasRowId) = await ReadSchemaAsync(connection, tableName, cancellationToken).ConfigureAwait(false);
        RequireEditable(schema);

        if (key is null)
        {
            throw new InvalidOperationException("该行缺少定位键，无法删除。");
        }

        var where = hasRowId ? "rowid" : QuoteIdentifier(schema.Columns[KeyColumnIndex(schema)].Name);
        await using var command = connection.CreateCommand();
        command.CommandText = $"DELETE FROM {QuoteIdentifier(schema.Name)} WHERE {where} = $key";
        command.Parameters.AddWithValue("$key", key);
        var affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (affected == 0)
        {
            throw new InvalidOperationException("目标行已不存在，可能已被其他窗口删除。");
        }
    }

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

    internal static string QuoteIdentifier(string identifier) =>
        "\"" + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    internal static void ValidateTableName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("名称不能为空。", nameof(name));
        }

        if (name.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("名称包含无效字符。", nameof(name));
        }
    }

    private static async Task<SqliteConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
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

    private static void RequireEditable(TableSchemaInfo schema)
    {
        if (!schema.IsEditable)
        {
            throw new InvalidOperationException("该表没有主键也没有 rowid，只能只读查看。");
        }
    }

    private static void RequireValueCount(TableSchemaInfo schema, IReadOnlyList<object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count != schema.Columns.Count)
        {
            throw new ArgumentException("值的数量与列数不一致。", nameof(values));
        }
    }

    private static bool IsAutoKey(TableColumnInfo column, object? value) =>
        column.IsAutoIncrement && (value is null or DBNull or "" or 0 or 0L);

    private static void EnsureRequiredValues(IEnumerable<(TableColumnInfo column, object? value)> columns)
    {
        foreach (var (column, value) in columns)
        {
            if (column.IsNullable || column.IsAutoIncrement)
            {
                continue;
            }

            if (value is null or DBNull || (value is string text && text.Length == 0 && !IsTextType(column.DataType)))
            {
                throw new InvalidOperationException($"列 {column.Name} 不允许为空。");
            }
        }
    }

    private static object ToDbValue(object? value, TableColumnInfo column)
    {
        if (value is null or DBNull)
        {
            return DBNull.Value;
        }

        if (value is string text && !IsTextType(column.DataType) && string.IsNullOrWhiteSpace(text))
        {
            if (!column.IsNullable)
            {
                throw new InvalidOperationException($"列 {column.Name} 不允许为空。");
            }

            return DBNull.Value;
        }

        return value;
    }

    private static object? Normalize(object value) => value is DBNull ? null : value;

    private static bool IsTextType(string dataType)
    {
        if (string.IsNullOrWhiteSpace(dataType))
        {
            return true;
        }

        return dataType.Contains("CHAR", StringComparison.OrdinalIgnoreCase) ||
            dataType.Contains("CLOB", StringComparison.OrdinalIgnoreCase) ||
            dataType.Contains("TEXT", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"^[A-Za-z0-9_ (),]+$")]
    private static partial Regex ColumnTypePattern();
}