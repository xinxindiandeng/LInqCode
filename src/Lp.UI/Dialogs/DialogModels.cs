namespace Lp.UI.Dialogs;

/// <summary>连接对话框展示的驱动信息；由组合根从驱动注册表映射，UI 不直接依赖驱动程序集。</summary>
public sealed record ConnectionDriverOption(string Id, string Name);

/// <summary>连接测试结果；错误文本必须已脱敏，不得包含明文密码。</summary>
public sealed record ConnectionTestResult(bool Success, string? Error);

/// <summary>UI 可编辑的选项子集；由组合根映射到 settings.json。</summary>
public sealed record UiPreferences(
    string Culture,
    bool ProcessIsolation,
    int SoftCancelMs,
    int HardCancelMs,
    string Theme = "light",
    bool ShowResultsPanel = true)
{
    public static UiPreferences Default { get; } = new("zh-Hans", true, 2000, 5000);
}
