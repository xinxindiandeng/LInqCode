using Microsoft.Data.SqlClient;

namespace Lp.Drivers.EFCore;

/// <summary>SQL Server 静态驱动。</summary>
public sealed class SqlServerDriver : EfCoreDriverBase
{
    public const string Id = "lp.efcore.sqlserver";

    public override string DriverId => Id;

    public override string Name => "SQL Server";

    protected override string ProviderNamespace => "Microsoft.Data.SqlClient";

    protected override Type ProviderConnectionType => typeof(SqlConnection);
}
