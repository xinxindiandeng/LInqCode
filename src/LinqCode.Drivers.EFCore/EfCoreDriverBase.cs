using System.Data.Common;
using LinqCode.Abstractions.Connections;
using LinqCode.Extensibility;

namespace LinqCode.Drivers.EFCore;

public sealed record TestConnectionResult(bool Success, string? Error, string? MissingAssembly)
{
    public static TestConnectionResult Ok { get; } = new(true, null, null);

    public static TestConnectionResult Fail(string error) => new(false, error, null);

    public static TestConnectionResult Missing(string assembly) =>
        new(false, $"缺少驱动程序集 {assembly}，请重新安装或修复安装。", assembly);
}

/// <summary>SQLite / SQL Server 静态驱动的公共连接、引用与错误处理。</summary>
public abstract class EfCoreDriverBase : DataContextDriver
{
    public abstract string DriverId { get; }

    protected abstract string ProviderNamespace { get; }

    protected abstract Type ProviderConnectionType { get; }

    public override string Author => "LinqCode";

    public override string GetConnectionDescription(IConnectionInfo cxInfo)
    {
        var builder = new DbConnectionStringBuilder();
        if (!string.IsNullOrWhiteSpace(cxInfo.ConnectionString))
        {
            builder.ConnectionString = cxInfo.ConnectionString;
        }

        var source = GetValue(builder, "Data Source")
            ?? GetValue(builder, "Server")
            ?? cxInfo.AttachFile
            ?? "(未指定数据源)";
        var database = GetValue(builder, "Initial Catalog") ?? GetValue(builder, "Database");

        return string.IsNullOrEmpty(database) ? $"{source}" : $"{source} / {database}";
    }

    public override bool TestConnection(IConnectionInfo cxInfo) => TestConnectionDetailed(cxInfo).Success;

    public TestConnectionResult TestConnectionDetailed(IConnectionInfo cxInfo)
    {
        ArgumentNullException.ThrowIfNull(cxInfo);

        try
        {
            using var connection = CreateConnection(cxInfo);
            connection.Open();
            return TestConnectionResult.Ok;
        }
        catch (Exception ex) when (FindMissingAssembly(ex) is { } missing)
        {
            return TestConnectionResult.Missing(missing);
        }
        catch (Exception ex)
        {
            return TestConnectionResult.Fail(SecretScrubber.Scrub(ex.Message));
        }
    }

    public override IEnumerable<string> GetAssembliesToAdd(IConnectionInfo cxInfo)
    {
        var location = ProviderConnectionType.Assembly.Location;
        return string.IsNullOrEmpty(location) ? [] : [location];
    }

    public override IEnumerable<string> GetNamespacesToAdd(IConnectionInfo cxInfo) =>
        [ProviderNamespace, "System.Data.Common"];

    /// <summary>供执行管线创建连接；连接串已在内存中完成密码注入。</summary>
    public DbConnection CreateConnectionForExecution(IConnectionInfo cxInfo) => CreateConnection(cxInfo);

    protected virtual DbConnection CreateConnection(IConnectionInfo cxInfo) =>
        ConnectionFactory.Create(cxInfo, ProviderConnectionType);

    private static string? GetValue(DbConnectionStringBuilder builder, string key) =>
        builder.TryGetValue(key, out var value) && value is not null ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : null;

    private string? FindMissingAssembly(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var isMissing = current is FileNotFoundException or FileLoadException or TypeLoadException;
            if (!isMissing)
            {
                continue;
            }

            if (current is FileNotFoundException { FileName: { Length: > 0 } fileName })
            {
                return Path.GetFileNameWithoutExtension(fileName);
            }

            return ProviderConnectionType.Assembly.GetName().Name;
        }

        return null;
    }
}
