using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LinqCode.Abstractions.Database;
using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore.Database;

public sealed partial class SqliteTableService : ITableDataService
{
    // 校验与换算：可编辑判定、值个数、必填、自增键、CLR → SQLite 值。放宽任一条都要连着 ToDbValue 看。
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
}