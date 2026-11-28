using System.Data.Common;

namespace LinqCode.Abstractions.Connections;

/// <summary>
/// 一次执行用的连接快照。仅在内存中携带已解析的连接串，禁止序列化到磁盘或日志。
/// </summary>
public sealed record QueryConnection
{
    public required string Name { get; init; }

    public required string DriverId { get; init; }

    public required string ConnectionString { get; init; }

    public string? AttachFile { get; init; }

    /// <summary>避免记录/诊断意外打印连接串。</summary>
    public override string ToString() => Name;
}

/// <summary>把连接快照变为未打开的提供程序连接。由组合根注入实现。</summary>
public interface IQueryConnectionFactory
{
    DbConnection Create(QueryConnection connection);
}
