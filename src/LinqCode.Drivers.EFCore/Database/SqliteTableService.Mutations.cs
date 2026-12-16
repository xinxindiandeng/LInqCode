using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LinqCode.Abstractions.Database;
using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore.Database;

public sealed partial class SqliteTableService : ITableDataService
{
    // 增删改：都先取 schema 再校验再发 SQL，三者共用同一套列值换算。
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

        var insert = new StringBuilder("INSERT INTO ").Append(QuoteIdentifier(schema.Name));
        if (columns.Count == 0)
        {
            // 全是自增主键且未给值：SQL 不允许空的 "() VALUES ()"。
            insert.Append(" DEFAULT VALUES");
        }
        else
        {
            insert.Append(" (").AppendJoin(", ", columns.Select(item => QuoteIdentifier(item.column.Name)));
            insert.Append(") VALUES (");
            insert.AppendJoin(", ", columns.Select((_, index) => "$p" + index));
            insert.Append(')');
        }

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
}