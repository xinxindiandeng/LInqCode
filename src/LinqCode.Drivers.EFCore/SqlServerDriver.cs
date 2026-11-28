using Microsoft.Data.SqlClient;

namespace LinqCode.Drivers.EFCore;

/// <summary>SQL Server 静态驱动。</summary>
public sealed class SqlServerDriver : EfCoreDriverBase
{
    /// <summary>与 <see cref="LinqCode.Abstractions.Connections.KnownDrivers.SqlServer"/> 同值。</summary>
    public const string Id = LinqCode.Abstractions.Connections.KnownDrivers.SqlServer;

    public override string DriverId => Id;

    public override string Name => "SQL Server";

    protected override string ProviderNamespace => "Microsoft.Data.SqlClient";

    protected override Type ProviderConnectionType => typeof(SqlConnection);
}
