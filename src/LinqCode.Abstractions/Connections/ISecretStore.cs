namespace LinqCode.Abstractions.Connections;

/// <summary>平台密钥库契约。连接仓库通过它保存密码；缺失时应拒绝写入明文。</summary>
public interface ISecretStore
{
    bool IsAvailable { get; }

    Task SetAsync(string key, string secret, CancellationToken cancellationToken = default);

    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);

    Task DeleteAsync(string key, CancellationToken cancellationToken = default);
}
