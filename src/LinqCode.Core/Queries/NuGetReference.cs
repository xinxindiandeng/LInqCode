namespace LinqCode.Core.Queries;

/// <summary>头部 NuGet 引用：<c>Id</c>、<c>Id,Version</c>，或 File-Based App 的 <c>Id@Version</c>。</summary>
public sealed record NuGetReference(string Id, string? Version)
{
    public static NuGetReference Parse(string text)
    {
        var trimmed = text.Trim();
        // 逗号是 .linq 头部的写法，@ 是 .NET 10 #:package 的写法，两种都接受。
        var separator = trimmed.IndexOfAny([',', '@']);
        if (separator < 0)
        {
            return new NuGetReference(trimmed, null);
        }

        var version = trimmed[(separator + 1)..].Trim();
        return new NuGetReference(trimmed[..separator].Trim(), version.Length == 0 ? null : version);
    }

    public override string ToString() => Version is null ? Id : $"{Id},{Version}";
}
