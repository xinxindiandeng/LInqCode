using LinqCode.Abstractions.Connections;

namespace LinqCode.Abstractions.Schema;

/// <summary>懒加载 Schema 提供方。展开节点时才访问数据库。</summary>
public interface ISchemaProvider
{
    string DriverId { get; }

    bool CanHandle(IConnectionInfo connection);

    Task<IReadOnlyList<SchemaNode>> GetRootAsync(IConnectionInfo connection, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SchemaNode>> GetChildrenAsync(
        IConnectionInfo connection,
        SchemaNode node,
        CancellationToken cancellationToken = default);
}
