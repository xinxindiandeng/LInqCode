using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using LinqCode.Abstractions.Net;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

public sealed partial class UpdateClient : IUpdateService
{
    // 检查/下载的统一流水线：取清单 → 比版本 → 可选下载 → 分步结果。步骤文案直接进 UI，改动要看 Report。
    private async Task<UpdateCheckReport> RunAsync(bool download, CancellationToken cancellationToken)
    {
        var steps = new List<string>();
        if (_configError is not null)
        {
            steps.Add($"配置：{_configError}");
        }

        if (!Uri.TryCreate(_options.ManifestUrl, UriKind.Absolute, out var manifestUri)
            || manifestUri.Scheme != Uri.UriSchemeHttps)
        {
            steps.Add("配置：更新源不可用（默认跟随 GitHub 仓库；如需覆盖，在 updates.json 配置 manifestUrl/githubRepo 或设置环境变量 LINQCODE_GITHUB_REPO）。");
            return Fail(steps);
        }

        if (!UpdateManifestReader.IsKnownChannel(_options.Channel))
        {
            steps.Add($"配置：未知通道 {_options.Channel}。");
            return Fail(steps);
        }

        UpdateManifest? manifest;
        try
        {
            var json = await GetStringAsync(manifestUri, MaxManifestBytes, cancellationToken).ConfigureAwait(false);
            if (!UpdateManifestReader.TryRead(json, out manifest, out var readError))
            {
                steps.Add($"读取清单：失败，{readError}");
                return Fail(steps);
            }
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            steps.Add($"读取清单：失败，{Describe(ex)}");
            return Fail(steps);
        }

        steps.Add($"读取清单：通过（version={manifest!.Version} channel={manifest.Channel}）");

        if (!File.Exists(_options.PublicKeyPath))
        {
            steps.Add($"验签：失败，找不到更新公钥：{_options.PublicKeyPath}");
            return Fail(steps, manifest);
        }

        var publicKey = await File.ReadAllTextAsync(_options.PublicKeyPath, cancellationToken).ConfigureAwait(false);
        if (!UpdateManifestSignature.TryVerify(manifest, publicKey, out var signatureError))
        {
            steps.Add($"验签：失败，{signatureError}");
            return Fail(steps, manifest);
        }

        steps.Add($"验签：通过（{UpdateManifestSignature.Algorithm}）");

        var decision = UpdateEvaluator.Evaluate(manifest, _currentVersion, _options.Channel);
        steps.Add($"判定：{decision.Availability}，{decision.Message}");

        if (!decision.CanApply)
        {
            return new UpdateCheckReport(true, false, decision.IsMandatory, manifest.Version, manifest.Notes, steps);
        }

        if (!download)
        {
            return new UpdateCheckReport(true, true, decision.IsMandatory, manifest.Version, manifest.Notes, steps);
        }

        try
        {
            if (!Uri.TryCreate(manifest.Url, UriKind.Absolute, out var packageUri)
                || packageUri.Scheme != Uri.UriSchemeHttps)
            {
                steps.Add("下载：失败，安装包地址必须是 https。");
                return Fail(steps, manifest);
            }

            var temp = Path.Combine(Path.GetTempPath(), $"lp-update-{Guid.NewGuid():N}.zip");
            try
            {
                await DownloadToFileAsync(packageUri, temp, MaxPackageBytes, cancellationToken).ConfigureAwait(false);
                steps.Add($"下载：通过（{new FileInfo(temp).Length / 1024} KB）");

                var actual = await UpdatePackageVerifier.ComputeSha256Async(temp, cancellationToken).ConfigureAwait(false);
                if (!UpdatePackageVerifier.Matches(manifest, actual, out var hashError))
                {
                    steps.Add($"哈希：失败，{hashError}");
                    return Fail(steps, manifest);
                }

                steps.Add("哈希：通过");

                var staged = UpdateInstaller.Install(
                    temp,
                    manifest.Version,
                    _options.InstallRoot,
                    previousVersion: _currentVersion,
                    configSourceDirectory: AppContext.BaseDirectory);
                steps.Add($"暂存：通过（{staged}；previous={(UpdateInstaller.ReadPointer(_options.InstallRoot, UpdateInstaller.PreviousPointer) ?? "无")}）");
                return new UpdateCheckReport(true, true, decision.IsMandatory, manifest.Version, manifest.Notes, steps, staged);
            }
            finally
            {
                TryDelete(temp);
            }
        }
        catch (Exception ex) when (IsTransportFailure(ex) || ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            steps.Add($"下载/暂存：失败，{Describe(ex)}");
            return Fail(steps, manifest);
        }
    }
}
