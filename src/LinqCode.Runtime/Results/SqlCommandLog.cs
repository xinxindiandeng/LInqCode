using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace LinqCode.Runtime.Results;

/// <summary>收集一次查询执行期间真正发到数据库的 SQL 文本，供结果区的 SQL 页签展示。</summary>
internal static class SqlCommandLog
{
    private static readonly AsyncLocal<List<string>?> Ambient = new();

    public static List<string>? Current => Ambient.Value;

    /// <summary>为当前查询开一段收集区间；离开作用域后恢复上一层的收集器。</summary>
    public static IDisposable Begin(out List<string> log)
    {
        log = [];
        var previous = Ambient.Value;
        Ambient.Value = log;
        return new Scope(previous);
    }

    internal static void Record(List<string> log, string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return;
        }

        lock (log)
        {
            log.Add(sql);
        }
    }

    private sealed class Scope(List<string>? previous) : IDisposable
    {
        public void Dispose() => Ambient.Value = previous;
    }
}

/// <summary>
/// 包在真实连接外面，只做一件事：把命令执行的 SQL 文本记进收集器。
/// EF Core 通过 <see cref="DbConnection.CreateCommand"/> 取命令，因此同样会被记录。
/// </summary>
internal sealed class SqlLoggingConnection(DbConnection inner, List<string> log) : DbConnection
{
    [AllowNull]
    public override string ConnectionString
    {
        get => inner.ConnectionString;
        set => inner.ConnectionString = value;
    }

    public override string Database => inner.Database;

    public override string DataSource => inner.DataSource;

    public override string ServerVersion => inner.ServerVersion;

    public override ConnectionState State => inner.State;

    public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);

    public override void Open() => inner.Open();

    public override Task OpenAsync(CancellationToken cancellationToken) => inner.OpenAsync(cancellationToken);

    public override void Close() => inner.Close();

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
        inner.BeginTransaction(isolationLevel);

    protected override DbCommand CreateDbCommand() => new SqlLoggingCommand(inner.CreateCommand(), log);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

}

/// <summary>命令包装：执行前记录 <see cref="DbCommand.CommandText"/>，其余成员全部转发。</summary>
internal sealed class SqlLoggingCommand(DbCommand inner, List<string> log) : DbCommand
{
    [AllowNull]
    public override string CommandText
    {
        get => inner.CommandText;
        set => inner.CommandText = value;
    }

    public override int CommandTimeout
    {
        get => inner.CommandTimeout;
        set => inner.CommandTimeout = value;
    }

    public override CommandType CommandType
    {
        get => inner.CommandType;
        set => inner.CommandType = value;
    }

    public override bool DesignTimeVisible
    {
        get => inner.DesignTimeVisible;
        set => inner.DesignTimeVisible = value;
    }

    public override UpdateRowSource UpdatedRowSource
    {
        get => inner.UpdatedRowSource;
        set => inner.UpdatedRowSource = value;
    }

    protected override DbConnection? DbConnection
    {
        get => inner.Connection;
        // 外层包装器会被 DbConnection.CreateCommand 回填到命令上；真实命令仍绑定原连接。
        set { }
    }

    protected override DbParameterCollection DbParameterCollection => inner.Parameters;

    protected override DbTransaction? DbTransaction
    {
        get => inner.Transaction;
        set => inner.Transaction = value;
    }

    public override void Cancel() => inner.Cancel();

    public override void Prepare() => inner.Prepare();

    protected override DbParameter CreateDbParameter() => inner.CreateParameter();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        Record();
        return inner.ExecuteReader(behavior);
    }

    protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(
        CommandBehavior behavior,
        CancellationToken cancellationToken)
    {
        Record();
        return await inner.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
    }

    public override int ExecuteNonQuery()
    {
        Record();
        return inner.ExecuteNonQuery();
    }

    public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
    {
        Record();
        return await inner.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public override object? ExecuteScalar()
    {
        Record();
        return inner.ExecuteScalar();
    }

    public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
    {
        Record();
        return await inner.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }


    private void Record() => SqlCommandLog.Record(log, CommandText);
}
