using LinqCode.Runtime.Updates;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>更新源配置：GitHub Release 清单地址解析、优先级与非法坐标拒绝。</summary>
public sealed class UpdateOptionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-update-options-" + Guid.NewGuid().ToString("N"));
    private readonly string? _previousRepo = Environment.GetEnvironmentVariable(UpdateOptions.GitHubRepoVariable);

    public UpdateOptionsTests()
    {
        Directory.CreateDirectory(_dir);
        Environment.SetEnvironmentVariable(UpdateOptions.GitHubRepoVariable, null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(UpdateOptions.GitHubRepoVariable, _previousRepo);
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void GitHubRepoResolvesLatestReleaseManifestAsset()
    {
        WriteConfig("""{ "githubRepo": "owner/linqcode" }""");

        var options = UpdateOptions.Load(_dir, out var error);

        Assert.Null(error);
        Assert.Equal("owner/linqcode", options.GitHubRepo);
        Assert.Equal(
            "https://github.com/owner/linqcode/releases/latest/download/manifest-wpf-stable.json",
            options.ManifestUrl);
    }

    [Fact]
    public void GitHubRepoUsesFrontendSpecificAsset()
    {
        WriteConfig("""{ "githubRepo": "owner/linqcode" }""");

        var options = UpdateOptions.Load(_dir, out _, frontend: "arc");

        Assert.Equal(
            "https://github.com/owner/linqcode/releases/latest/download/manifest-arc-stable.json",
            options.ManifestUrl);
    }

    [Fact]
    public void ExplicitManifestUrlWinsOverGitHubRepo()
    {
        WriteConfig("""{ "githubRepo": "owner/linqcode", "manifestUrl": "https://cdn.example.com/manifest.json" }""");

        var options = UpdateOptions.Load(_dir, out _);

        Assert.Equal("https://cdn.example.com/manifest.json", options.ManifestUrl);
    }

    [Fact]
    public void BetaChannelRequiresExplicitManifestUrl()
    {
        WriteConfig("""{ "githubRepo": "owner/linqcode", "channel": "beta" }""");

        var options = UpdateOptions.Load(_dir, out var error);

        Assert.Empty(options.ManifestUrl);
        Assert.NotNull(error);
        Assert.Contains("stable", error);
    }

    [Fact]
    public void InvalidRepoIsRejectedWithoutThrowing()
    {
        WriteConfig("""{ "githubRepo": "https://evil.example/repo" }""");

        var options = UpdateOptions.Load(_dir, out var error);

        Assert.Equal(string.Empty, options.GitHubRepo);
        Assert.NotNull(error);
        Assert.Contains("owner/repo", error);
        Assert.Empty(options.ManifestUrl);
    }

    [Fact]
    public void DefaultsToBuiltInGitHubRepoWhenNothingConfigured()
    {
        var options = UpdateOptions.Load(_dir, out var error);

        Assert.Null(error);
        Assert.Equal(UpdateOptions.DefaultGitHubRepo, options.GitHubRepo);
        Assert.Equal(
            $"https://github.com/{UpdateOptions.DefaultGitHubRepo}/releases/latest/download/manifest-wpf-stable.json",
            options.ManifestUrl);
    }

    [Fact]
    public void EnvironmentVariableIsUsedWhenConfigMissing()
    {
        Environment.SetEnvironmentVariable(UpdateOptions.GitHubRepoVariable, "env/repo");

        var options = UpdateOptions.Load(_dir, out var error);

        Assert.Null(error);
        Assert.Equal("env/repo", options.GitHubRepo);
        Assert.Equal(
            "https://github.com/env/repo/releases/latest/download/manifest-wpf-stable.json",
            options.ManifestUrl);
    }

    private void WriteConfig(string json) => File.WriteAllText(Path.Combine(_dir, "updates.json"), json);
}
