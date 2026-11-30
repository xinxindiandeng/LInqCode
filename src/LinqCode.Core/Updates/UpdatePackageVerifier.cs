using System.Security.Cryptography;

namespace LinqCode.Core.Updates;

/// <summary>安装包的哈希校验：签名过了只说明清单可信，包本身还要再对一次 SHA-256。</summary>
public static class UpdatePackageVerifier
{
    /// <summary>计算文件的小写十六进制 SHA-256。</summary>
    public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken = default)
    {
        // 这一处不能用 ConfigureAwait(false)：CFA 作用于 IAsyncDisposable 会返回
        // ConfiguredAsyncDisposable，stream 就不再是 Stream，没法传给 HashDataAsync。
#pragma warning disable CA2007 // 见上：类型会变成 ConfiguredAsyncDisposable
        await using var stream = File.OpenRead(path);
#pragma warning restore CA2007
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>把清单声明的哈希与实际值比对。</summary>
    public static bool Matches(UpdateManifest manifest, string actualSha256, out string error)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(actualSha256))
        {
            error = "没有实际哈希可比对。";
            return false;
        }

        if (!string.Equals(manifest.Sha256, actualSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            error = $"安装包哈希不匹配：清单 {manifest.Sha256}，实际 {actualSha256.Trim()}";
            return false;
        }

        return true;
    }

    /// <summary>读取文件并比对清单哈希。</summary>
    public static async Task<bool> MatchesFileAsync(
        UpdateManifest manifest,
        string path,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        var actual = await ComputeSha256Async(path, cancellationToken).ConfigureAwait(false);
        return Matches(manifest, actual, out _);
    }
}
