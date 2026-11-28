using System.Net;
using LinqCode.Abstractions.Ai;
using LinqCode.AI.Safety;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class EndpointValidatorTests
{
    [Fact]
    public async Task PublicEndpointIsAllowed()
    {
        var validator = Create(IPAddress.Parse("93.184.216.34"));

        var uri = await validator.ValidateAsync("https://ai.test/v1", CancellationToken.None);

        Assert.Equal("ai.test", uri.Host);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("172.16.5.4")]
    [InlineData("192.168.1.10")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    public async Task NonPublicIpAddressIsRejected(string address)
    {
        var validator = Create(IPAddress.Parse(address));

        var error = await Assert.ThrowsAsync<AiException>(() =>
            validator.ValidateAsync("https://ai.test/v1", CancellationToken.None));

        Assert.Equal(AiErrorCodes.EndpointRejected, error.Code);
    }

    [Theory]
    [InlineData("::1")]
    [InlineData("fd00::1")]
    [InlineData("fe80::1")]
    [InlineData("::ffff:10.0.0.1")]
    public async Task NonPublicIpv6AddressIsRejected(string address)
    {
        var validator = Create(IPAddress.Parse(address));

        var error = await Assert.ThrowsAsync<AiException>(() =>
            validator.ValidateAsync("https://ai.test/v1", CancellationToken.None));

        Assert.Equal(AiErrorCodes.EndpointRejected, error.Code);
    }

    [Theory]
    [InlineData("http://localhost/v1")]
    [InlineData("https://metadata.google.internal/v1")]
    [InlineData("https://user:pass@ai.test/v1")]
    [InlineData("ftp://ai.test/v1")]
    [InlineData("not-a-url")]
    public async Task MalformedOrLocalEndpointIsRejectedWithoutResolving(string endpoint)
    {
        var validator = new EndpointValidator((_, _) => throw new InvalidOperationException("不应解析"));

        var error = await Assert.ThrowsAsync<AiException>(() =>
            validator.ValidateAsync(endpoint, CancellationToken.None));

        Assert.Equal(AiErrorCodes.EndpointRejected, error.Code);
    }

    [Fact]
    public async Task RedirectTargetIsRevalidated()
    {
        var validator = Create(IPAddress.Parse("93.184.216.34"));

        var error = await Assert.ThrowsAsync<AiException>(() =>
            validator.ValidateRedirectAsync(
                new Uri("https://169.254.169.254/latest/meta-data"),
                CancellationToken.None));

        Assert.Equal(AiErrorCodes.EndpointRejected, error.Code);
    }

    private static EndpointValidator Create(IPAddress address) =>
        new((host, _) => Task.FromResult(new[]
        {
            IPAddress.TryParse(host, out var parsed) ? parsed : address,
        }));
}