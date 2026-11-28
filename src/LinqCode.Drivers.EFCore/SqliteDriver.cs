using Microsoft.Data.Sqlite;

namespace LinqCode.Drivers.EFCore;

/// <summary>SQLite 静态驱动：无需服务器，连接串或附加文件给出数据库路径。</summary>
public sealed class SqliteDriver : EfCoreDriverBase
{
    /// <summary>与 <see cref="LinqCode.Abstractions.Connections.KnownDrivers.Sqlite"/> 同值：抽象层要用它判「文件还在不在」。</summary>
    public const string Id = LinqCode.Abstractions.Connections.KnownDrivers.Sqlite;

    public override string DriverId => Id;

    public override string Name => "SQLite";

    protected override string ProviderNamespace => "Microsoft.Data.Sqlite";

    protected override Type ProviderConnectionType => typeof(SqliteConnection);
}
