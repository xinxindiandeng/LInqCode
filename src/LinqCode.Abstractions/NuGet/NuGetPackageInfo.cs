namespace LinqCode.Abstractions.NuGet;

/// <summary>NuGet 搜索结果中的一项。</summary>
public sealed record NuGetPackageInfo(
    string Id,
    string Version,
    string? Description = null,
    string? Authors = null);