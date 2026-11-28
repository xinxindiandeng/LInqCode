using System.Net;
using LinqCode.Runtime.Updates;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>更新失败提示：不把 HTTP/网络异常的英文原文直接抛给用户。</summary>
public sealed class UpdateClientTests
{
    // 用公网 IP 字面量做主机名：走 Dns 校验但不需要真实网络。
    private static UpdateClient CreateClient(HttpMessageHandler handler) => new(
        new UpdateOptions(
            ManifestUrl: "https://1.1.1.1/manifest-wpf-stable.json",
            Channel: "stable",
            PublicKeyPath: "missing.pem",
            InstallRoot: Path.Combine(Path.GetTempPath(), "lp-update-client-tests")),
        currentVersion: "0.1.0",
        http: new HttpClient(handler));

    [Fact]
    public async Task NotFoundIsReportedInChinese()
    {
        var report = await CreateClient(new StubHandler(HttpStatusCode.NotFound)).CheckAsync();

        Assert.False(report.IsValid);
        var last = report.Steps[^1];
        Assert.Contains("404", last);
        Assert.Contains("找不到更新清单", last);
        Assert.DoesNotContain("Response status code", last);
    }

    [Fact]
    public async Task TransportFailureIsReportedInChinese()
    {
        var report = await CreateClient(new ThrowingHandler()).CheckAsync();

        Assert.False(report.IsValid);
        Assert.Contains("网络连接失败", report.Steps[^1]);
    }

    private sealed class StubHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("The SSL connection could not be established");
    }
}
