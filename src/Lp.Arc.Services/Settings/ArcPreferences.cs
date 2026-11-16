namespace Lp.Arc.Services.Settings;

/// <summary>
/// Arc 前端的设置快照。字段语义与 WPF 版 <c>AppSettings</c> 对齐，
/// 但单独存一份：两个前端共用一个 settings.json 会出现「谁最后写谁赢」，模式也容易串。
/// </summary>
/// <remarks>
/// 这里刻意没有任何连接字符串、AI Key、口令字段：需要密钥的场景只允许存 <c>secret://</c> 引用，
/// 由平台密钥库解析；设置文件本身永远是可明文查看的普通配置。
/// </remarks>
public sealed record ArcPreferences
{
    /// <summary>界面语言；空字符串表示跟随系统。</summary>
    public string Culture { get; init; } = "zh-Hans";

    /// <summary>主题：<c>system</c> / <c>light</c> / <c>dark</c>。</summary>
    public string Theme { get; init; } = "system";

    /// <summary>编辑器字号（WPF 默认 13）。</summary>
    public double FontSize { get; init; } = 13;

    public bool WordWrap { get; init; }

    public bool HotReload { get; init; }

    public bool ShowExplorer { get; init; } = true;

    public bool ShowResultsPanel { get; init; } = true;

    /// <summary>是否进程隔离执行；改动需要重启（组合根在启动时决定）。</summary>
    public bool ProcessIsolation { get; init; }

    /// <summary>取消的软等待毫秒数；改动需要重启。</summary>
    public int SoftCancelMs { get; init; } = 2000;

    /// <summary>取消的硬超时毫秒数；改动需要重启。</summary>
    public int HardCancelMs { get; init; } = 5000;

    /// <summary>把损坏/手改出来的值收回到可用范围，避免一份坏配置让界面起不来。</summary>
    public ArcPreferences Normalize()
    {
        var soft = SoftCancelMs > 0 ? SoftCancelMs : 2000;
        var hard = HardCancelMs >= soft ? HardCancelMs : 5000;
        var theme = Theme?.Trim().ToLowerInvariant() switch
        {
            "light" => "light",
            "dark" => "dark",
            _ => "system",
        };

        return this with
        {
            Culture = Culture?.Trim() ?? string.Empty,
            Theme = theme,
            FontSize = Math.Clamp(FontSize, 8, 32),
            SoftCancelMs = soft,
            HardCancelMs = hard,
        };
    }
}
