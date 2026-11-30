using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Abstractions.NuGet;

namespace LinqCode.Runtime.NuGet;

public sealed partial class NuGetRestorer : IPackageRestorer, IDisposable
{
    // 版本解析：先看缓存，再决定要不要去 feed 上把浮动版本（如 1.*）定成具体版本。
    private async Task<PackageRef> EnsureRestoredAsync(PackageRef package, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(package.Id))
        {
            throw new NuGetRestoreException("包标识不能为空。");
        }

        var resolved = NeedsVersionResolution(package.Version)
            ? new PackageRef(package.Id, await ResolveVersionAsync(package, cancellationToken).ConfigureAwait(false))
            : package;

        if (_cache.TryGet(resolved, out _))
        {
            return resolved;
        }

        var nupkg = await DownloadPackageAsync(resolved, cancellationToken).ConfigureAwait(false);
        try
        {
            _cache.Put(resolved, nupkg);
        }
        finally
        {
            if (File.Exists(nupkg))
            {
                File.Delete(nupkg);
            }
        }

        return resolved;
    }

    private static bool NeedsVersionResolution(string version) =>
        version.Length == 0
        || version == "*"
        || version.EndsWith(".*", StringComparison.Ordinal)
        || version.StartsWith('[') || version.StartsWith('(');

    private async Task<string> ResolveVersionAsync(PackageRef package, CancellationToken cancellationToken)
    {
        var spec = package.Version.Trim();
        if (spec.StartsWith('[') || spec.StartsWith('('))
        {
            throw new NuGetRestoreException($"包 {package.Id} 使用了暂不支持的版本范围“{spec}”，请改为精确版本或 1.*。");
        }

        var versions = await FetchVersionsAsync(package.Id, cancellationToken).ConfigureAwait(false);
        var stable = versions.Where(version => !version.Contains('-', StringComparison.Ordinal)).ToArray();
        var candidates = stable.Length > 0 ? stable : versions;

        if (spec is "" or "*")
        {
            return candidates.Max(NuGetVersionComparer.Instance)
                ?? throw new NuGetRestoreException($"包 {package.Id} 没有可用版本。");
        }

        if (spec.EndsWith(".*", StringComparison.Ordinal))
        {
            var prefix = spec[..^1];
            return candidates
                .Where(version => version.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Max(NuGetVersionComparer.Instance)
                ?? throw new NuGetRestoreException($"包 {package.Id} 没有匹配 {spec} 的版本。");
        }

        return spec;
    }
}
