namespace LinqCode.Abstractions.NuGet;

/// <summary>查询引用的 NuGet 包。</summary>
public sealed record PackageRef(string Id, string Version)
{
    public override string ToString() => $"{Id}/{Version}";
}
