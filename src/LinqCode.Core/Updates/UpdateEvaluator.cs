namespace LinqCode.Core.Updates;

/// <summary>清单与本地版本的比对结论。</summary>
public enum UpdateAvailability
{
    /// <summary>已是最新（或本地更高）。</summary>
    UpToDate,

    /// <summary>有可安装的新版本。</summary>
    Available,

    /// <summary>清单通道与本地通道不同，按「降级默认禁止」处理。</summary>
    ChannelMismatch,

    /// <summary>清单版本低于本地版本：拒绝降级。</summary>
    DowngradeRejected,

    /// <summary>清单自相矛盾（版本不高于本地，却声明了高于本地的 minVersion）。</summary>
    ManifestInconsistent,

    /// <summary>清单已过期：签名有效但发布时间窗口已过，拒绝重放旧清单。</summary>
    Expired,
}

/// <summary>比对结果：能否安装、是否强制、以及一句可展示的说明。</summary>
public sealed record UpdateDecision(UpdateAvailability Availability, string Message, bool IsMandatory = false)
{
    /// <summary>是否应当提示用户安装。</summary>
    public bool CanApply => Availability == UpdateAvailability.Available;
}

/// <summary>版本比对：通道、降级、最低可运行版本三条规则都在这里。</summary>
public static class UpdateEvaluator
{
    /// <summary>按当前版本与通道评估清单。</summary>
    /// <param name="now">可注入的当前时间（测试用）；默认取 UTC 现在。</param>
    public static UpdateDecision Evaluate(
        UpdateManifest manifest,
        string currentVersion,
        string currentChannel,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (!UpdateVersion.TryParse(currentVersion, out var current))
        {
            throw new ArgumentException($"当前版本不是合法 SemVer：{currentVersion}", nameof(currentVersion));
        }

        // 有效期先于版本判断：一份过期的旧清单即使签名有效也不能把用户钉在旧版本上。
        var instant = now ?? DateTimeOffset.UtcNow;
        if (!DateTimeOffset.TryParse(manifest.ExpiresAt, out var expires)
            || instant > expires)
        {
            return new UpdateDecision(
                UpdateAvailability.Expired,
                $"更新清单已于 {manifest.ExpiresAt} 过期，已忽略。");
        }

        if (!string.Equals(manifest.Channel, currentChannel, StringComparison.OrdinalIgnoreCase))
        {
            return new UpdateDecision(
                UpdateAvailability.ChannelMismatch,
                $"清单通道 {manifest.Channel} 与本地通道 {currentChannel} 不一致，已忽略。");
        }

        var hasMinVersion = UpdateVersion.TryParse(manifest.MinVersion, out var minVersion);
        var belowMinimum = hasMinVersion && current < minVersion;

        if (!UpdateVersion.TryParse(manifest.Version, out var target))
        {
            throw new ArgumentException($"清单版本不是合法 SemVer：{manifest.Version}", nameof(manifest));
        }

        if (target < current)
        {
            return new UpdateDecision(
                UpdateAvailability.DowngradeRejected,
                $"清单版本 {target} 低于本地 {current}，已拒绝降级。");
        }

        if (target == current)
        {
            return belowMinimum
                ? new UpdateDecision(
                    UpdateAvailability.ManifestInconsistent,
                    $"本地 {current} 低于清单要求的最低版本 {minVersion}，但清单版本并不更高，无法据此升级。")
                : new UpdateDecision(
                    UpdateAvailability.UpToDate,
                    $"已是最新版本（本地 {current}，清单 {target}）。");
        }

        if (belowMinimum)
        {
            return new UpdateDecision(
                UpdateAvailability.Available,
                $"必须升级：本地 {current} 低于最低可运行版本 {minVersion}，清单提供 {target}。",
                IsMandatory: true);
        }

        return new UpdateDecision(
            UpdateAvailability.Available,
            $"发现新版本 {target}（本地 {current}）。");
    }
}
