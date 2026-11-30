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

    [GeneratedRegex(@"^[A-Za-z0-9_ (),]+$")]
    private static partial Regex ColumnTypePattern();
}