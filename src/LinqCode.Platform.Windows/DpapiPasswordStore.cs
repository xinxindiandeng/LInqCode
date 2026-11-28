using System.Security.Cryptography;
using System.Text;
using LinqCode.Platform.Abstractions;

namespace LinqCode.Platform.Windows;

/// <summary>DPAPI(CurrentUser) 加密的单条凭据文件。文件名是键的 SHA-256，不泄露键名。</summary>
public sealed class DpapiPasswordStore : IPasswordStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LinqCode.SecretStore.v1");
    private readonly string _directory;

    public DpapiPasswordStore(string directory) => _directory = directory;

    public bool IsAvailable => OperatingSystem.IsWindows();

    public async Task SetAsync(string key, string secret, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(secret);
        EnsureAvailable();

        var bytes = Encoding.UTF8.GetBytes(secret);
        var protectedBytes = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        CryptographicOperations.ZeroMemory(bytes);

        Directory.CreateDirectory(_directory);
        var path = GetPath(key);
        var tmp = path + ".tmp";
        await File.WriteAllBytesAsync(tmp, protectedBytes, cancellationToken).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        EnsureAvailable();

        var path = GetPath(key);
        if (!File.Exists(path))
        {
            return null;
        }

        var protectedBytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var bytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var path = GetPath(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string GetPath(string key)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(_directory, hash + ".secret");
    }

    private void EnsureAvailable()
    {
        if (!IsAvailable)
        {
            throw new PlatformNotSupportedException("当前平台没有可用的安全存储后端。");
        }
    }
}
