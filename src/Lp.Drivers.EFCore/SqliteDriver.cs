using Microsoft.Data.Sqlite;

namespace Lp.Drivers.EFCore;

/// <summary>SQLite 静态驱动：无需服务器，连接串或附加文件给出数据库路径。</summary>
public sealed class SqliteDriver : EfCoreDriverBase
{
    public const string Id = "lp.efcore.sqlite";

    public override string DriverId => Id;

    public override string Name => "SQLite";

    protected override string ProviderNamespace => "Microsoft.Data.Sqlite";

    protected override Type ProviderConnectionType => typeof(SqliteConnection);
}
