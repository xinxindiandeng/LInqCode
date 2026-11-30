using System.Text.RegularExpressions;
using LinqCode.Abstractions.Debugging;
using Xunit;

namespace LinqCode.Debugger.Tests;

/// <summary>
/// 平台表有三份副本：`scripts/fetch-netcoredbg.ps1`（含 SHA-256）、<see cref="NetCoreDbgArtifact"/>、
/// `third-party/netcoredbg/README.md` 的表格。这里钉住前两份——它们直接决定「下载哪个包、复制哪个文件」，
/// 漂移的后果是把错平台的二进制塞进发布包，而且要等到用户启动调试才暴露。
/// </summary>
public sealed class NetCoreDbgPlatformTableTests
{
    /// <summary>脚本里每个 RID 一行：Asset / Kind / Sha256 / Adapter / Shim。</summary>
    private static readonly Regex DownloadedEntry = new(
        @"'(?<Rid>[a-z0-9][a-z0-9.\-]*)'\s*=\s*@\{\s*"
        + @"Asset\s*=\s*'(?<Asset>[^']+)'\s*;\s*"
        + @"Kind\s*=\s*'(?<Kind>[^']+)'\s*;\s*"
        + @"Sha256\s*=\s*'(?<Sha>[0-9a-fA-F]{64})'\s*;\s*"
        + @"Adapter\s*=\s*'(?<Adapter>[^']+)'\s*;\s*"
        + @"Shim\s*=\s*'(?<Shim>[^']+)'",
        RegexOptions.Compiled);

    [Fact]
    public void FetchScriptAndArtifactTableAgree()
    {
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "scripts", "fetch-netcoredbg.ps1"));
        var entries = DownloadedEntry.Matches(script)
            .Select(match => new
            {
                Rid = match.Groups["Rid"].Value,
                Asset = match.Groups["Asset"].Value,
                Kind = match.Groups["Kind"].Value,
                Adapter = match.Groups["Adapter"].Value,
                Shim = match.Groups["Shim"].Value,
            })
            .ToList();

        // 不写死「恰好 4 条」：断命中了哪些 RID。新增平台时这条会直接告诉你差谁，
        // 而不是给一句「期望 4，实际 5」。
        string[] expected = ["win-x64", "linux-x64", "linux-arm64", "osx-arm64"];
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            entries.Select(entry => entry.Rid).Order(StringComparer.Ordinal));

        foreach (var entry in entries)
        {
            var artifact = NetCoreDbgArtifact.For(entry.Rid);
            Assert.True(artifact.IsSupported);
            Assert.Equal(entry.Asset, artifact.ArchiveName);
            Assert.Equal(entry.Adapter, artifact.AdapterFileName);
            Assert.Equal(entry.Shim, artifact.ShimFileName);

            // Kind 决定解压分支：zip 走 Expand-Archive、tar.gz 走 TarReader，判错就根本解不开包。
            Assert.Equal(
                entry.Asset.EndsWith(".zip", StringComparison.Ordinal) ? "zip" : "tar.gz",
                entry.Kind);
        }
    }

    [Fact]
    public void IntelMacIsDeliberatelyAbsentFromBothTables()
    {
        // 上游 3.2.0-1092 没有 osx-x64：下载表里不能有它，C# 侧必须如实报「不支持」，
        // 否则会变成「去下一个官方根本没发布的包」。
        // 注意不能对整份脚本断言 DoesNotContain：脚本文案里特意解释了「没有 osx-x64」。
        var script = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "scripts", "fetch-netcoredbg.ps1"));
        var rids = DownloadedEntry.Matches(script)
            .Select(match => match.Groups["Rid"].Value)
            .ToList();

        Assert.DoesNotContain("osx-x64", rids);
        Assert.False(NetCoreDbgArtifact.For("osx-x64").IsSupported);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "LinqCode.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("无法定位仓库根目录（LinqCode.sln）。");
    }
}
