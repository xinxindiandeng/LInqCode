using LinqCode.Arc.Localization;
using LinqCode.Core.Updates;

namespace LinqCode.Arc.Services.Updates;

/// <summary>一次更新检查的完整结果（命令行与门禁都只认这一个结构）。</summary>
/// <param name="IsValid">清单可信（读取通过 + 签名通过 + 给了包则哈希通过）。</param>
/// <param name="Steps">逐条检查记录，便于在报告与日志里定位是哪一步失败。</param>
/// <param name="Manifest">解析出的清单（读取失败时为 <c>null</c>）。</param>
/// <param name="Decision">版本判定（读取或验签失败时为 <c>null</c>）。</param>
public sealed record UpdateCheckReport(
    bool IsValid,
    IReadOnlyList<string> Steps,
    UpdateManifest? Manifest = null,
    UpdateDecision? Decision = null);

/// <summary>更新清单的本地校验：发布门禁与将来的「检查更新」入口共用这一条链。</summary>
/// <remarks>
/// 顺序是刻意的：**先验签、再比版本**。先比版本的话，一个被篡改的清单可以靠
/// 「版本号写高一点」让用户看到「发现新版本」，而签名失败的信息要更晚才暴露。
/// 包哈希同样在版本判定之前完成 —— 下载不到的包不该先告诉用户「可以升级」。
/// </remarks>
public static class ArcUpdateService
{
    /// <summary>公钥随程序分发的文件名。</summary>
    public const string PublicKeyFileName = "update-public-key.pem";

    /// <summary>取词：键存在用本地化文本，否则回退（与 <see cref="OutputPanelModel"/> 同一套路）。</summary>
    private static string Loc(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

    private static string Format(string key, string fallback, params string[] args) =>
        ArcLocalizationHub.Current?.Format(key, args) ?? fallback;

    /// <summary>按「读取 → 验签 → 包哈希 → 版本判定」的顺序校验一份清单。</summary>
    public static async Task<UpdateCheckReport> CheckAsync(
        string manifestPath,
        string? packagePath,
        string? publicKeyPath,
        string currentVersion,
        string channel,
        CancellationToken cancellationToken = default)
    {
        var steps = new List<string>();

        if (!File.Exists(manifestPath))
        {
            steps.Add(Format("Update.ReadMissing", $"读取：失败，清单不存在：{manifestPath}", manifestPath));
            return new UpdateCheckReport(false, steps);
        }

        var json = await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);
        if (!UpdateManifestReader.TryRead(json, out var manifest, out var readError))
        {
            steps.Add(Format("Update.ReadFailed", $"读取：失败，{readError}", readError));
            return new UpdateCheckReport(false, steps);
        }

        steps.Add(Format(
            "Update.ReadPassed",
            $"读取：通过（version={manifest!.Version} channel={manifest.Channel} sha256={Shorten(manifest.Sha256)}）",
            manifest.Version,
            manifest.Channel,
            Shorten(manifest.Sha256)));

        var keyFile = publicKeyPath ?? Path.Combine(AppContext.BaseDirectory, PublicKeyFileName);
        if (!File.Exists(keyFile))
        {
            steps.Add(Format("Update.KeyMissing", $"验签：失败，找不到更新公钥：{keyFile}", keyFile));
            return new UpdateCheckReport(false, steps, manifest);
        }

        var publicKey = await File.ReadAllTextAsync(keyFile, cancellationToken).ConfigureAwait(false);
        if (!UpdateManifestSignature.TryVerify(manifest, publicKey, out var signatureError))
        {
            steps.Add(Format("Update.VerifyFailed", $"验签：失败，{signatureError}", signatureError));
            return new UpdateCheckReport(false, steps, manifest);
        }

        steps.Add(Format(
            "Update.VerifyPassed",
            $"验签：通过（{UpdateManifestSignature.Algorithm}，公钥 {Path.GetFileName(keyFile)}）",
            UpdateManifestSignature.Algorithm,
            Path.GetFileName(keyFile)));

        if (!string.IsNullOrWhiteSpace(packagePath))
        {
            if (!File.Exists(packagePath))
            {
                steps.Add(ArcLocalizationHub.Current?.Format("Update.HashPackageMissing", packagePath)
                    ?? $"哈希：失败，安装包不存在：{packagePath}");
                return new UpdateCheckReport(false, steps, manifest);
            }

            var actual = await UpdatePackageVerifier.ComputeSha256Async(packagePath, cancellationToken).ConfigureAwait(false);
            if (!UpdatePackageVerifier.Matches(manifest, actual, out var hashError))
            {
                steps.Add(ArcLocalizationHub.Current?.Format("Update.HashFailed", hashError)
                    ?? $"哈希：失败，{hashError}");
                return new UpdateCheckReport(false, steps, manifest);
            }

            steps.Add(ArcLocalizationHub.Current?.Format("Update.HashPassed", Path.GetFileName(packagePath), Shorten(actual))
                ?? $"哈希：通过（{Path.GetFileName(packagePath)} = {Shorten(actual)}）");
        }
        else
        {
            steps.Add(Loc("Update.HashSkipped", "哈希：跳过（未指定安装包）"));
        }

        var decision = UpdateEvaluator.Evaluate(manifest, currentVersion, channel);
        steps.Add(Format(
            "Update.Decision",
            $"判定：{decision.Availability}，{decision.Message}",
            decision.Availability.ToString(),
            decision.Message));
        return new UpdateCheckReport(true, steps, manifest, decision);
    }

    private static string Shorten(string hash) =>
        hash.Length <= 12 ? hash : string.Concat(hash.AsSpan(0, 12), "…");
}
