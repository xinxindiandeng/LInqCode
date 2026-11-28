using System.Data.Common;

namespace LinqCode.Runtime.Results;

/// <summary>
/// 查询内访问当前所选连接的入口。连接串只在执行期间驻留内存，从不写入编译缓存。
/// </summary>
public static class Database
{
    private static readonly AsyncLocal<Func<DbConnection>?> Ambient = new();

    public static bool IsAvailable => Ambient.Value is not null;

    /// <summary>打开当前连接。调用方负责释放。</summary>
    public static DbConnection Open()
    {
        var connection = Create();
        connection.Open();
        return connection;
    }

    /// <summary>异步打开当前连接。调用方负责释放。</summary>
    public static async Task<DbConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = Create();
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    internal static IDisposable Use(Func<DbConnection>? factory)
    {
        var previous = Ambient.Value;
        Ambient.Value = factory;
        return new Scope(previous);
    }

    private static DbConnection Create()
    {
        var connection = Ambient.Value?.Invoke()
            ?? throw new InvalidOperationException("当前查询没有选择的数据库连接。");

        // 有 SQL 收集区间时外面再套一层，记录 EF / ADO 实际执行的语句。
        return SqlCommandLog.Current is { } log ? new SqlLoggingConnection(connection, log) : connection;
    }

    private sealed class Scope(Func<DbConnection>? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}
