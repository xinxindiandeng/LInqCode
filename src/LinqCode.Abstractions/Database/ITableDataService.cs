namespace LinqCode.Abstractions.Database;

/// <summary>表编辑用列定义：建表对话框与数据编辑共用。</summary>
public sealed record TableColumnInfo(
    string Name,
    string DataType,
    bool IsNullable = true,
    bool IsPrimaryKey = false,
    bool IsAutoIncrement = false);

/// <summary>可编辑表的元数据。<see cref="IsEditable"/> 为 false 时只读展示。</summary>
public sealed record TableSchemaInfo(
    string Name,
    IReadOnlyList<TableColumnInfo> Columns,
    bool IsEditable = true);

/// <summary>一行数据：Values 与列顺序对齐；Key 是服务私有的行标识（不展示）。</summary>
public sealed record TableRowData(IReadOnlyList<object?> Values, object? Key);

/// <summary>一页数据：TotalCount 用于翻页，Offset 是当前页起点。</summary>
public sealed record TablePage(
    IReadOnlyList<string> Columns,
    IReadOnlyList<TableRowData> Rows,
    int TotalCount,
    int Offset);

/// <summary>
/// 表级数据维护：读取分页数据、增删改行，以及建表/删表/改名。
/// 只处理结构化数据，不拼接用户输入的 SQL 文本。
/// </summary>
public interface ITableDataService
{
    string DriverId { get; }

    Task<IReadOnlyList<TableSchemaInfo>> GetTablesAsync(
        string connectionString,
        CancellationToken cancellationToken = default);

    Task<TableSchemaInfo> GetTableAsync(
        string connectionString,
        string tableName,
        CancellationToken cancellationToken = default);

    Task<TablePage> LoadRowsAsync(
        string connectionString,
        string tableName,
        int offset,
        int count,
        CancellationToken cancellationToken = default);

    Task InsertRowAsync(
        string connectionString,
        string tableName,
        IReadOnlyList<object?> values,
        CancellationToken cancellationToken = default);

    Task UpdateRowAsync(
        string connectionString,
        string tableName,
        object? key,
        IReadOnlyList<object?> values,
        CancellationToken cancellationToken = default);

    Task DeleteRowAsync(
        string connectionString,
        string tableName,
        object? key,
        CancellationToken cancellationToken = default);

    Task CreateTableAsync(
        string connectionString,
        TableSchemaInfo schema,
        CancellationToken cancellationToken = default);

    Task DropTableAsync(
        string connectionString,
        string tableName,
        CancellationToken cancellationToken = default);

    Task RenameTableAsync(
        string connectionString,
        string tableName,
        string newName,
        CancellationToken cancellationToken = default);
}