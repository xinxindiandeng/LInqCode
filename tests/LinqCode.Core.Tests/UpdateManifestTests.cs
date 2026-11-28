using System.Security.Cryptography;
using System.Text.Json;
using LinqCode.Core.Updates;
using Xunit;

namespace LinqCode.Core.Tests;

public sealed class UpdateManifestTests
{
    private const string ValidSha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    // 固定时间戳：版本判定测试要不依赖机器时钟，签名负载测试要能逐字节断言。
    private const string PublishedAt = "2026-01-01T00:00:00.0000000Z";
    private const string ExpiresAt = "2099-01-01T00:00:00.0000000Z";

    /// <summary>生成一对测试密钥（每次新生成，签名与验签都走真实 ECDSA 路径）。</summary>
    private static (ECDsa Key, string PublicKeyPem) CreateKey()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key, key.ExportSubjectPublicKeyInfoPem());
    }

    private static UpdateManifest NewManifest(string version = "0.2.0", string channel = "stable", string notes = "修复若干问题") =>
        new()
        {
            Version = version,
            Channel = channel,
            Url = "https://example.test/lp/LinqCode.Arc-0.2.0-win-x64.zip",
            Sha256 = ValidSha,
            Signature = "AA==",
            Notes = notes,
            MinVersion = null,
            PublishedAt = PublishedAt,
            ExpiresAt = ExpiresAt,
        };

    private static string ToJson(UpdateManifest manifest) => JsonSerializer.Serialize(new
    {
        version = manifest.Version,
        channel = manifest.Channel,
        url = manifest.Url,
        sha256 = manifest.Sha256,
        signature = manifest.Signature,
        notes = manifest.Notes,
        minVersion = manifest.MinVersion,
        publishedAt = manifest.PublishedAt,
        expiresAt = manifest.ExpiresAt,
    });

    [Fact]
    public void ReadsCompleteManifest()
    {
        var json = ToJson(NewManifest() with { MinVersion = "0.1.0" });

        Assert.True(UpdateManifestReader.TryRead(json, out var manifest, out var error), error);
        Assert.NotNull(manifest);
        Assert.Equal("0.2.0", manifest.Version);
        Assert.Equal("stable", manifest.Channel);
        Assert.Equal("0.1.0", manifest.MinVersion);
        Assert.Equal(ValidSha, manifest.Sha256);
        Assert.Equal(PublishedAt, manifest.PublishedAt);
        Assert.Equal(ExpiresAt, manifest.ExpiresAt);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("channel")]
    [InlineData("url")]
    [InlineData("sha256")]
    [InlineData("signature")]
    [InlineData("publishedAt")]
    [InlineData("expiresAt")]
    public void RejectsMissingRequiredField(string field)
    {
        using var document = JsonDocument.Parse(ToJson(NewManifest()));
        var payload = new Dictionary<string, object?>();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Name != field)
            {
                payload[property.Name] = property.Value.ValueKind == JsonValueKind.Null
                    ? null
                    : property.Value.GetString();
            }
        }

        Assert.False(UpdateManifestReader.TryRead(JsonSerializer.Serialize(payload), out _, out var error));
        Assert.Contains(field, error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("not-a-time", ExpiresAt)]
    [InlineData(PublishedAt, "not-a-time")]
    public void RejectsMalformedTimestamps(string published, string expires)
    {
        var json = ToJson(NewManifest() with { PublishedAt = published, ExpiresAt = expires });

        Assert.False(UpdateManifestReader.TryRead(json, out _, out var error));
        Assert.Contains("时间戳", error);
    }

    [Fact]
    public void RejectsNonPositiveValidityWindow()
    {
        var json = ToJson(NewManifest() with { ExpiresAt = PublishedAt });

        Assert.False(UpdateManifestReader.TryRead(json, out _, out var error));
        Assert.Contains("expiresAt", error);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("nightly")]
    public void RejectsUnknownChannel(string channel)
    {
        var json = ToJson(NewManifest() with { Channel = channel });

        Assert.False(UpdateManifestReader.TryRead(json, out _, out var error));
        Assert.Contains("通道", error);
    }

    [Theory]
    [InlineData("not-a-hash")]
    [InlineData("0123456789abcdef")]
    [InlineData("zzzz6789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123")]
    public void RejectsMalformedSha256(string sha)
    {
        var json = ToJson(NewManifest() with { Sha256 = sha });

        Assert.False(UpdateManifestReader.TryRead(json, out _, out var error));
        Assert.Contains("sha256", error);
    }

    [Theory]
    [InlineData("ftp://example.test/a.zip")]
    [InlineData("file:///c:/a.zip")]
    [InlineData("not a url")]
    public void RejectsNonHttpUrl(string url)
    {
        var json = ToJson(NewManifest() with { Url = url });

        Assert.False(UpdateManifestReader.TryRead(json, out _, out var error));
        Assert.Contains("地址", error);
    }

    [Fact]
    public void RejectsMalformedVersion()
    {
        var json = ToJson(NewManifest() with { Version = "0.2" + ".x" });

        Assert.False(UpdateManifestReader.TryRead(json, out _, out var error));
        Assert.Contains("版本号", error);
    }

    // ---- 签名 ----

    [Fact]
    public void SignatureRoundTrips()
    {
        var (key, pem) = CreateKey();
        using (key)
        {
            var manifest = NewManifest() with { Signature = string.Empty };
            manifest = manifest with { Signature = UpdateManifestSignature.Sign(manifest, key) };

            Assert.True(UpdateManifestSignature.TryVerify(manifest, pem, out var error), error);
        }
    }

    [Theory]
    [InlineData("version")]
    [InlineData("channel")]
    [InlineData("url")]
    [InlineData("sha256")]
    [InlineData("notes")]
    [InlineData("minVersion")]
    [InlineData("publishedAt")]
    [InlineData("expiresAt")]
    public void TamperedFieldBreaksSignature(string field)
    {
        var (key, pem) = CreateKey();
        using (key)
        {
            var manifest = NewManifest() with { Signature = string.Empty, MinVersion = "0.1.0" };
            manifest = manifest with { Signature = UpdateManifestSignature.Sign(manifest, key) };

            var tampered = field switch
            {
                "version" => manifest with { Version = "9.9.9" },
                "channel" => manifest with { Channel = "beta" },
                "url" => manifest with { Url = "https://evil.test/a.zip" },
                "sha256" => manifest with { Sha256 = new string('a', 64) },
                "notes" => manifest with { Notes = "被改过的说明" },
                "publishedAt" => manifest with { PublishedAt = "2026-01-02T00:00:00.0000000Z" },
                "expiresAt" => manifest with { ExpiresAt = "2099-01-02T00:00:00.0000000Z" },
                _ => manifest with { MinVersion = "0.0.1" },
            };

            Assert.False(UpdateManifestSignature.TryVerify(tampered, pem, out var error));
            Assert.Contains("签名", error);
        }
    }

    [Fact]
    public void SignatureFromOtherKeyIsRejected()
    {
        var (signingKey, _) = CreateKey();
        var (_, otherPem) = CreateKey();
        using (signingKey)
        {
            var manifest = NewManifest() with { Signature = string.Empty };
            manifest = manifest with { Signature = UpdateManifestSignature.Sign(manifest, signingKey) };

            Assert.False(UpdateManifestSignature.TryVerify(manifest, otherPem, out var error));
            Assert.Contains("签名", error);
        }
    }

    [Fact]
    public void TruncatedSignatureIsRejected()
    {
        var (key, pem) = CreateKey();
        using (key)
        {
            var manifest = NewManifest() with { Signature = string.Empty };
            var signature = Convert.FromBase64String(UpdateManifestSignature.Sign(manifest, key));
            manifest = manifest with { Signature = Convert.ToBase64String(signature[..32]) };

            Assert.False(UpdateManifestSignature.TryVerify(manifest, pem, out var error));
            Assert.Contains("长度", error);
        }
    }

    [Fact]
    public void MissingPublicKeyIsRejected()
    {
        Assert.False(UpdateManifestSignature.TryVerify(NewManifest(), string.Empty, out var error));
        Assert.Contains("公钥", error);
    }

    /// <summary>
    /// 负载格式是发布脚本与客户端之间的字节级契约：改了格式，已发布的清单立刻全部失效。
    /// 这里把它钉死，改格式时必须同步改脚本与版本前缀。
    /// </summary>
    [Fact]
    public void SignedPayloadHasStableLayout()
    {
        var manifest = new UpdateManifest
        {
            Version = "0.2.0",
            Channel = "stable",
            Url = "https://example.test/a.zip",
            Sha256 = ValidSha,
            Signature = "ignored",
            Notes = "第一行\r\n第二行",
            MinVersion = null,
            PublishedAt = PublishedAt,
            ExpiresAt = ExpiresAt,
        };

        var payload = UpdateManifestSignature.BuildSignedPayload(manifest);

        // 只剔除 \r：长度前缀已经消掉「notes 里有换行」的歧义，换行本身要保留。
        var expected = "lp-update-manifest-v2\n"
            + "5:0.2.0\n"
            + "6:stable\n"
            + "26:https://example.test/a.zip\n"
            + $"64:{ValidSha}\n"
            + "7:第一行\n第二行\n"
            + "0:\n"
            + $"{PublishedAt.Length}:{PublishedAt}\n"
            + $"{ExpiresAt.Length}:{ExpiresAt}\n";
        Assert.Equal(expected, payload);
        // 签名不含 signature 字段本身：否则签不出来也验不了。
        Assert.DoesNotContain("ignored", payload, StringComparison.Ordinal);
    }

    [Fact]
    public void SignedPayloadUsesV2Prefix()
    {
        Assert.Equal("lp-update-manifest-v2", UpdateManifestSignature.PayloadVersion);
    }

    // ---- 版本判定 ----

    [Theory]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("1.0.1", "1.0.0", 1)]
    [InlineData("1.0.0", "1.0.1", -1)]
    [InlineData("1.0.0", "1.0.0-beta", 1)]
    [InlineData("1.0.0-beta", "1.0.0", -1)]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta", -1)]
    [InlineData("1.0.0+build.9", "1.0.0", 0)]
    public void VersionOrdering(string left, string right, int expected)
    {
        Assert.True(UpdateVersion.TryParse(left, out var a));
        Assert.True(UpdateVersion.TryParse(right, out var b));
        Assert.Equal(expected, Math.Sign(a.CompareTo(b)));
    }

    [Theory]
    [InlineData("01.0.0")]       // 主版本前导零
    [InlineData("1.02.0")]       // 次版本前导零
    [InlineData("1.0.03")]       // 修订号前导零
    [InlineData("1.0.0-beta.01")] // 预发布数字段前导零
    [InlineData("1.0.0-beta_1")] // 下划线非法
    [InlineData("1.0.0-be%ta")]  // 百分号非法
    [InlineData("1.0.0-beta..1")] // 空预发布段
    public void InvalidSemVerIsRejected(string text)
    {
        Assert.False(UpdateVersion.TryParse(text, out _));
    }

    [Theory]
    [InlineData("0.0.0")]
    [InlineData("1.0.0-0")]
    [InlineData("1.0.0-alpha.1+build.5")]
    public void ValidSemVerIsAccepted(string text)
    {
        Assert.True(UpdateVersion.TryParse(text, out _));
    }

    [Fact]
    public void NewerVersionIsAvailable()
    {
        var decision = UpdateEvaluator.Evaluate(NewManifest("0.2.0"), "0.1.0", "stable");

        Assert.Equal(UpdateAvailability.Available, decision.Availability);
        Assert.True(decision.CanApply);
        Assert.False(decision.IsMandatory);
    }

    [Fact]
    public void SameVersionIsUpToDate()
    {
        var decision = UpdateEvaluator.Evaluate(NewManifest("0.1.0"), "0.1.0", "stable");

        Assert.Equal(UpdateAvailability.UpToDate, decision.Availability);
        Assert.False(decision.CanApply);
    }

    [Fact]
    public void OlderVersionIsRejectedAsDowngrade()
    {
        var decision = UpdateEvaluator.Evaluate(NewManifest("0.1.0"), "0.2.0", "stable");

        Assert.Equal(UpdateAvailability.DowngradeRejected, decision.Availability);
        Assert.False(decision.CanApply);
    }

    [Fact]
    public void ChannelMismatchIsIgnored()
    {
        var decision = UpdateEvaluator.Evaluate(NewManifest("0.2.0", channel: "beta"), "0.1.0", "stable");

        Assert.Equal(UpdateAvailability.ChannelMismatch, decision.Availability);
        Assert.False(decision.CanApply);
    }

    [Fact]
    public void ExpiredManifestIsIgnored()
    {
        var manifest = NewManifest("0.2.0") with { ExpiresAt = "2026-02-01T00:00:00.0000000Z" };
        var decision = UpdateEvaluator.Evaluate(
            manifest, "0.1.0", "stable", DateTimeOffset.Parse("2026-03-01T00:00:00Z"));

        Assert.Equal(UpdateAvailability.Expired, decision.Availability);
        Assert.False(decision.CanApply);
        Assert.Contains("过期", decision.Message);
    }

    [Fact]
    public void ManifestAtExpiryBoundaryIsStillApplied()
    {
        var manifest = NewManifest("0.2.0") with { ExpiresAt = "2026-02-01T00:00:00.0000000Z" };
        var decision = UpdateEvaluator.Evaluate(
            manifest, "0.1.0", "stable", DateTimeOffset.Parse("2026-02-01T00:00:00Z"));

        Assert.Equal(UpdateAvailability.Available, decision.Availability);
        Assert.True(decision.CanApply);
    }

    [Fact]
    public void BelowMinimumVersionIsMandatory()
    {
        var manifest = NewManifest("0.3.0") with { MinVersion = "0.2.0" };
        var decision = UpdateEvaluator.Evaluate(manifest, "0.1.0", "stable");

        Assert.Equal(UpdateAvailability.Available, decision.Availability);
        Assert.True(decision.IsMandatory);
        Assert.Contains("必须升级", decision.Message);
    }

    [Fact]
    public void ManifestBelowMinimumButNotNewerIsInconsistent()
    {
        var manifest = NewManifest("0.1.0") with { MinVersion = "0.2.0" };
        var decision = UpdateEvaluator.Evaluate(manifest, "0.1.0", "stable");

        Assert.Equal(UpdateAvailability.ManifestInconsistent, decision.Availability);
        Assert.False(decision.CanApply);
    }

    // ---- 包哈希 ----

    [Fact]
    public async Task PackageHashMatchesAndRejectsTamperedFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lp-update-{Guid.NewGuid():N}.zip");
        await File.WriteAllTextAsync(path, "payload");
        try
        {
            var actual = await UpdatePackageVerifier.ComputeSha256Async(path);
            Assert.Equal(64, actual.Length);

            var manifest = NewManifest() with { Sha256 = actual };
            Assert.True(UpdatePackageVerifier.Matches(manifest, actual, out var error), error);
            Assert.True(await UpdatePackageVerifier.MatchesFileAsync(manifest, path));

            Assert.False(UpdatePackageVerifier.Matches(manifest, new string('b', 64), out var mismatch));
            Assert.Contains("不匹配", mismatch);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
