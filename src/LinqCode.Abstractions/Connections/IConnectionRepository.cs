namespace LinqCode.Abstractions.Connections;

/// <summary>连接仓库。持久化到 connections.json；密码只保存为 secret:// 引用。</summary>
public interface IConnectionRepository
{
    IReadOnlyList<ConnectionInfo> Connections { get; }

    /// <summary>读取、清洗明文密码后的告警（例如密钥库不可用时已丢弃密码）。</summary>
    IReadOnlyList<string> LastWarnings { get; }

    Task LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>保存连接；password 非空时写入密钥库并把连接串中的密码替换为引用。</summary>
    Task SaveAsync(ConnectionInfo connection, string? password = null, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// 清除连接已保存的密码：删密钥库条目并清空 <c>PasswordRef</c>，保留连接本身。
    /// <c>SaveAsync(password: null)</c> 会刻意保留旧密码，所以密码管理器需要这个独立入口。
    /// </summary>
    Task ClearPasswordAsync(Guid id, CancellationToken cancellationToken = default);

    ConnectionInfo? FindById(Guid id);

    ConnectionInfo? FindByName(string name);

    /// <summary>默认导出脱敏 JSON；包含引用时不导出任何明文。</summary>
    string Export(bool includeSecretReferences = false);

    Task ImportAsync(string json, CancellationToken cancellationToken = default);
}

/// <summary>平台密钥库缺失时拒绝保存明文密码。</summary>
public sealed class SecretStoreUnavailableException : Exception
{
    public SecretStoreUnavailableException()
        : base("当前平台没有可用的密钥库，无法安全保存密码。请改用不含密码的连接串，或安装平台密钥后端。")
    {
    }
}
