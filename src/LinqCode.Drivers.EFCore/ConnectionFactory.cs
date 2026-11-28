using System.Data.Common;
using LinqCode.Abstractions.Connections;

namespace LinqCode.Drivers.EFCore;

internal static class ConnectionFactory
{
    public static DbConnection Create(IConnectionInfo connection, Type connectionType)
    {
        var factory = (DbConnection)Activator.CreateInstance(connectionType)!;
        factory.ConnectionString = BuildConnectionString(connection);
        return factory;
    }

    public static string BuildConnectionString(IConnectionInfo connection)
    {
        var builder = new DbConnectionStringBuilder();
        if (!string.IsNullOrWhiteSpace(connection.ConnectionString))
        {
            builder.ConnectionString = connection.ConnectionString;
        }

        if (!string.IsNullOrWhiteSpace(connection.AttachFile) && !builder.ContainsKey("Data Source"))
        {
            builder["Data Source"] = connection.AttachFile;
        }

        return builder.ConnectionString;
    }
}
