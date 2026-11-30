namespace LinqCode.Core.Settings;

public static partial class SettingsCatalog
{
    // 枚举型设置的候选值：语言/主题/默认语言。
    /// <summary>语言下拉的三项，与设置文件里的取值一一对应。</summary>
    private static readonly IReadOnlyList<SettingOption> CultureOptions =
    [
        new(string.Empty, "Settings.General.Culture.System"),
        new("zh-Hans", "Settings.General.Culture.ZhHans"),
        new("en", "Settings.General.Culture.En"),
    ];

    private static readonly IReadOnlyList<SettingOption> ThemeOptions =
    [
        new("system", "Settings.Appearance.Theme.System"),
        new("light", "Settings.Appearance.Theme.Light"),
        new("dark", "Settings.Appearance.Theme.Dark"),
    ];

    /// <summary>新建查询的默认语言；取值与 <see cref="LinqCode.Core.Queries.QueryKind"/> 的持久化名一致。</summary>
    private static readonly IReadOnlyList<SettingOption> DefaultLanguageOptions =
    [
        new("program", "Settings.General.DefaultLanguage.Program"),
        new("statements", "Settings.General.DefaultLanguage.Statements"),
        new("expression", "Settings.General.DefaultLanguage.Expression"),
        new("sql", "Settings.General.DefaultLanguage.Sql"),
    ];
}
