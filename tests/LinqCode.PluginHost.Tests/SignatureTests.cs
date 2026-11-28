using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LinqCode.PluginHost;
using LinqCode.PluginHost.Discovery;
using Xunit;

namespace LinqCode.PluginHost.Tests;

public sealed class SignatureTests
{
    [Fact]
    public void ValidSignatureIsAccepted()
    {
        using var sandbox = new PluginSandbox();
        using var rsa = RSA.Create(2048);
        var directory = sandbox.AddPlugin("signed", "TestPlugins.GoodPlugin", "test.signed");
        SignManifest(directory, rsa);

        var item = PluginDiscovery.Inspect(directory, Environment(rsa, requireSignature: true));

        Assert.True(item.IsValid, item.ErrorMessage);
    }

    [Fact]
    public void TamperedManifestIsRejectedAsPlg013()
    {
        using var sandbox = new PluginSandbox();
        using var rsa = RSA.Create(2048);
        var directory = sandbox.AddPlugin("tampered", "TestPlugins.GoodPlugin", "test.tampered");
        SignManifest(directory, rsa);

        var path = Path.Combine(directory, "plugin.json");
        var manifest = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        manifest["name"] = "Tampered";
        File.WriteAllText(path, manifest.ToJsonString());

        var item = PluginDiscovery.Inspect(directory, Environment(rsa));

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.Signature, item.ErrorCode);
    }

    [Fact]
    public void SignatureWithoutTrustedKeyIsRejected()
    {
        using var sandbox = new PluginSandbox();
        using var rsa = RSA.Create(2048);
        var directory = sandbox.AddPlugin("untrusted", "TestPlugins.GoodPlugin", "test.untrusted");
        SignManifest(directory, rsa);

        var item = PluginDiscovery.Inspect(directory, Environment(publicKey: null));

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.Signature, item.ErrorCode);
        Assert.Contains("信任公钥", item.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingSignatureIsRejectedWhenRequired()
    {
        using var sandbox = new PluginSandbox();
        using var rsa = RSA.Create(2048);
        var directory = sandbox.AddPlugin("unsigned", "TestPlugins.GoodPlugin", "test.unsigned");

        var item = PluginDiscovery.Inspect(directory, Environment(rsa, requireSignature: true));

        Assert.False(item.IsValid);
        Assert.Equal(PluginErrorCodes.Signature, item.ErrorCode);
    }

    private static PluginHostEnvironment Environment(RSA? publicKey, bool requireSignature = false) =>
        new(
            new Version(1, 0, 0),
            new Version(1, 0),
            "net10.0",
            publicKey?.ExportSubjectPublicKeyInfoPem(),
            requireSignature);

    private static void SignManifest(string directory, RSA rsa)
    {
        var path = Path.Combine(directory, "plugin.json");
        var json = File.ReadAllText(path);
        var canonical = Encoding.UTF8.GetBytes(PluginSignature.Canonicalize(json));
        var signature = rsa.SignData(canonical, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var manifest = JsonNode.Parse(json)!.AsObject();
        manifest["signature"] = Convert.ToBase64String(signature);
        File.WriteAllText(path, manifest.ToJsonString());
    }
}
