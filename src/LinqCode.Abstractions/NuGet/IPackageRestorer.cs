namespace LinqCode.Abstractions.NuGet;

/// <summary>把包引用还原为可传给编译器的程序集路径。</summary>
public interface IPackageRestorer
{
    Task<IReadOnlyList<string>> RestoreAsync(
        IReadOnlyList<PackageRef> packages,
        CancellationToken cancellationToken);

    /// <summary>按关键字查询 NuGet 源，返回精简后的包信息。</summary>
    Task<IReadOnlyList<NuGetPackageInfo>> SearchAsync(string query, CancellationToken cancellationToken);

    /// <summary>列出指定包的可用版本（新版本在前）。</summary>
    Task<IReadOnlyList<string>> GetVersionsAsync(string packageId, CancellationToken cancellationToken);

    /// <summary>下载并解压到本地缓存，返回补全版本号后的引用。</summary>
    Task<PackageRef> DownloadAsync(PackageRef package, CancellationToken cancellationToken);

    /// <summary>删除本地缓存中的包；返回是否真的删除了内容。</summary>
    Task<bool> RemoveAsync(PackageRef package, CancellationToken cancellationToken);

    /// <summary>列出本地缓存中已完成的包。</summary>
    IReadOnlyList<PackageRef> GetCachedPackages();
}
