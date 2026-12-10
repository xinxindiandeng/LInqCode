using LinqCode.Runtime.NuGet;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>NuGet.config 的包源解析：这一层曾经完全没被读，配置写了也不生效。</summary>
public sealed class NuGetConfigSourcesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-nugetcfg-" + Guid.NewGuid().ToString("N"));

    public NuGetConfigSourcesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void ServiceIndexUrlBecomesFlatContainer()
    {
        // 配置里写的是服务索引，包下载要用 flat container：不换算就会 404 且错误只说「下载失败」。
        var sources = NuGetConfigSources.Parse(Write("""
            <?xml version="1.0" encoding="utf-8"?>
            <configuration>
              <packageSources>
                <add key="mirror" value="https://nuget.azure.cn/v3/index.json" />
                <add key="upstream" value="https://api.nuget.org/v3/index.json" />
              </packageSources>
            </configuration>
            """));

        Assert.Equal(
            ["https://nuget.azure.cn/v3-flatcontainer/", "https://api.nuget.org/v3-flatcontainer/"],
            sources.Select(source => source.AbsoluteUri));
    }

    [Fact]
    public void ClearDropsEarlierEntries()
    {
        var sources = NuGetConfigSources.Parse(Write("""
            <configuration>
              <packageSources>
                <add key="dropped" value="https://dropped.test/v3/index.json" />
                <clear />
                <add key="kept" value="https://kept.test/v3/index.json" />
              </packageSources>
            </configuration>
            """));

        Assert.Equal("https://kept.test/v3-flatcontainer/", Assert.Single(sources).AbsoluteUri);
    }

    [Fact]
    public void DisabledSourceIsSkipped()
    {
        var sources = NuGetConfigSources.Parse(Write("""
            <configuration>
              <packageSources>
                <add key="off" value="https://off.test/v3/index.json" />
                <add key="on" value="https://on.test/v3/index.json" />
              </packageSources>
              <disabledPackageSources>
                <add key="off" value="true" />
              </disabledPackageSources>
            </configuration>
            """));

        Assert.Equal("https://on.test/v3-flatcontainer/", Assert.Single(sources).AbsoluteUri);
    }

    [Fact]
    public void LocalDirectorySourceIsIgnored()
    {
        // 本地目录源要另外实现「扫描 nupkg」，这里明确不支持，不能把它当 HTTP 地址拼路径。
        var sources = NuGetConfigSources.Parse(Write("""
            <configuration>
              <packageSources>
                <add key="local" value="D:\packages" />
                <add key="net" value="https://net.test/v3/index.json" />
              </packageSources>
            </configuration>
            """));

        Assert.Equal("https://net.test/v3-flatcontainer/", Assert.Single(sources).AbsoluteUri);
    }

    [Fact]
    public void EnvironmentVariablesAreExpanded()
    {
        Environment.SetEnvironmentVariable("LP_NUGET_CFG_HOST", "expanded.test");
        try
        {
            var sources = NuGetConfigSources.Parse(Write("""
                <configuration>
                  <packageSources>
                    <add key="env" value="https://%LP_NUGET_CFG_HOST%/v3/index.json" />
                  </packageSources>
                </configuration>
                """));

            Assert.Equal("https://expanded.test/v3-flatcontainer/", Assert.Single(sources).AbsoluteUri);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LP_NUGET_CFG_HOST", null);
        }
    }

    [Fact]
    public void BrokenConfigYieldsNoSourcesInsteadOfThrowing()
    {
        // 配置坏了不能把查询拖死：返回空列表，调用方退回默认源。
        Assert.Empty(NuGetConfigSources.Parse(Write("<configuration><packageSources>")));
    }

    [Fact]
    public void LoadWalksUpFromStartDirectory()
    {
        var nested = Path.Combine(_dir, "a", "b", "c");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(_dir, "NuGet.config"), """
            <configuration>
              <packageSources>
                <add key="up" value="https://up.test/v3/index.json" />
              </packageSources>
            </configuration>
            """);

        var sources = NuGetConfigSources.Load(nested);

        Assert.Equal("https://up.test/v3-flatcontainer/", Assert.Single(sources).AbsoluteUri);
    }

    private string Write(string xml)
    {
        var path = Path.Combine(_dir, "NuGet.config");
        File.WriteAllText(path, xml);
        return path;
    }
}
