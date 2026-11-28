using LinqCode.Core.Settings;

namespace LinqCode.UI.Dialogs;

/// <summary>
/// 把共享设置目录映射到 WPF 的 <see cref="UiPreferences"/>。
/// </summary>
/// <remarks>
/// 弹窗只经 <see cref="ISettingsBinder"/> 读写，因此这里也是「WPF 到底支持哪几项」的唯一声明：
/// 目录里有、这里没列的条目不会出现在界面上，避免出现改了没反应的开关。
/// 目录里每一条在当前实现中都能落地；<see cref="IsSupported"/> 仍逐键列出，
/// 是为了以后某前端缺字段时能明确「这一项不显示」，而不是让用户改一个没反应的开关。
/// </remarks>
public sealed class UiPreferencesSettingsBinder : ISettingsBinder
{
    public UiPreferencesSettingsBinder(UiPreferences current)
    {
        Current = current ?? throw new ArgumentNullException(nameof(current));
    }

    /// <summary>当前草稿；每次 <see cref="Write"/> 都换成新记录（record 不可变）。</summary>
    public UiPreferences Current { get; private set; }

    public bool IsSupported(string key) => key switch
    {
        SettingsCatalog.Culture => true,
        SettingsCatalog.Theme => true,
        SettingsCatalog.FontSize => true,
        SettingsCatalog.WordWrap => true,
        SettingsCatalog.ShowLineNumbers => true,
        SettingsCatalog.TabSize => true,
        SettingsCatalog.UseSpaces => true,
        SettingsCatalog.HotReload => true,
        SettingsCatalog.ShowResultsPanel => true,
        SettingsCatalog.ShowExplorer => true,
        SettingsCatalog.MaxRows => true,
        SettingsCatalog.MaxDepth => true,
        SettingsCatalog.MaxStringLength => true,
        SettingsCatalog.ProcessIsolation => true,
        SettingsCatalog.SoftCancelMs => true,
        SettingsCatalog.HardCancelMs => true,
        SettingsCatalog.DefaultLanguage => true,
        SettingsCatalog.CheckOnStart => true,
        SettingsCatalog.AutoSaveSeconds => true,
        SettingsCatalog.RecentLimit => true,
        SettingsCatalog.ShowStatusBar => true,
        SettingsCatalog.ToGrid => true,
        SettingsCatalog.AutoGenerateHeadings => true,
        SettingsCatalog.HighlightCurrentLine => true,
        SettingsCatalog.ShowWhitespace => true,
        SettingsCatalog.IndentGuides => true,
        SettingsCatalog.AutoCloseBrackets => true,
        _ => false,
    };

    public object? Read(string key) => key switch
    {
        SettingsCatalog.Culture => Current.Culture,
        SettingsCatalog.Theme => Current.Theme,
        SettingsCatalog.FontSize => Current.FontSize,
        SettingsCatalog.WordWrap => Current.WordWrap,
        SettingsCatalog.ShowLineNumbers => Current.ShowLineNumbers,
        SettingsCatalog.TabSize => (double)Current.TabSize,
        SettingsCatalog.UseSpaces => Current.UseSpaces,
        SettingsCatalog.HotReload => Current.HotReload,
        SettingsCatalog.ShowResultsPanel => Current.ShowResultsPanel,
        SettingsCatalog.ShowExplorer => Current.ShowExplorer,
        SettingsCatalog.MaxRows => (double)Current.MaxRows,
        SettingsCatalog.MaxDepth => (double)Current.MaxDepth,
        SettingsCatalog.MaxStringLength => (double)Current.MaxStringLength,
        SettingsCatalog.ProcessIsolation => Current.ProcessIsolation,
        SettingsCatalog.SoftCancelMs => (double)Current.SoftCancelMs,
        SettingsCatalog.HardCancelMs => (double)Current.HardCancelMs,
        SettingsCatalog.DefaultLanguage => Current.DefaultLanguage,
        SettingsCatalog.CheckOnStart => Current.CheckOnStart,
        SettingsCatalog.AutoSaveSeconds => (double)Current.AutoSaveSeconds,
        SettingsCatalog.RecentLimit => (double)Current.RecentLimit,
        SettingsCatalog.ShowStatusBar => Current.ShowStatusBar,
        SettingsCatalog.ToGrid => Current.ResultsToGrid,
        SettingsCatalog.AutoGenerateHeadings => Current.AutoGenerateHeadings,
        SettingsCatalog.HighlightCurrentLine => Current.HighlightCurrentLine,
        SettingsCatalog.ShowWhitespace => Current.ShowWhitespace,
        SettingsCatalog.IndentGuides => Current.IndentGuides,
        SettingsCatalog.AutoCloseBrackets => Current.AutoCloseBrackets,
        _ => null,
    };

    public void Write(string key, object? value)
    {
        Current = key switch
        {
            SettingsCatalog.Culture => Current with { Culture = value as string ?? string.Empty },
            SettingsCatalog.Theme => Current with { Theme = value as string ?? "system" },
            SettingsCatalog.FontSize => Current with { FontSize = ToDouble(value, Current.FontSize) },
            SettingsCatalog.WordWrap => Current with { WordWrap = ToBool(value) },
            SettingsCatalog.ShowLineNumbers => Current with { ShowLineNumbers = ToBool(value) },
            SettingsCatalog.TabSize => Current with { TabSize = ToInt(value, Current.TabSize) },
            SettingsCatalog.UseSpaces => Current with { UseSpaces = ToBool(value) },
            SettingsCatalog.HotReload => Current with { HotReload = ToBool(value) },
            SettingsCatalog.ShowResultsPanel => Current with { ShowResultsPanel = ToBool(value) },
            SettingsCatalog.ShowExplorer => Current with { ShowExplorer = ToBool(value) },
            SettingsCatalog.MaxRows => Current with { MaxRows = ToInt(value, Current.MaxRows) },
            SettingsCatalog.MaxDepth => Current with { MaxDepth = ToInt(value, Current.MaxDepth) },
            SettingsCatalog.MaxStringLength => Current with { MaxStringLength = ToInt(value, Current.MaxStringLength) },
            SettingsCatalog.ProcessIsolation => Current with { ProcessIsolation = ToBool(value) },
            SettingsCatalog.SoftCancelMs => Current with { SoftCancelMs = ToInt(value, Current.SoftCancelMs) },
            SettingsCatalog.HardCancelMs => Current with { HardCancelMs = ToInt(value, Current.HardCancelMs) },
            SettingsCatalog.DefaultLanguage => Current with { DefaultLanguage = value as string ?? Current.DefaultLanguage },
            SettingsCatalog.CheckOnStart => Current with { CheckOnStart = ToBool(value) },
            SettingsCatalog.AutoSaveSeconds => Current with { AutoSaveSeconds = ToInt(value, Current.AutoSaveSeconds) },
            SettingsCatalog.RecentLimit => Current with { RecentLimit = ToInt(value, Current.RecentLimit) },
            SettingsCatalog.ShowStatusBar => Current with { ShowStatusBar = ToBool(value) },
            SettingsCatalog.ToGrid => Current with { ResultsToGrid = ToBool(value) },
            SettingsCatalog.AutoGenerateHeadings => Current with { AutoGenerateHeadings = ToBool(value) },
            SettingsCatalog.HighlightCurrentLine => Current with { HighlightCurrentLine = ToBool(value) },
            SettingsCatalog.ShowWhitespace => Current with { ShowWhitespace = ToBool(value) },
            SettingsCatalog.IndentGuides => Current with { IndentGuides = ToBool(value) },
            SettingsCatalog.AutoCloseBrackets => Current with { AutoCloseBrackets = ToBool(value) },
            _ => Current,
        };
    }

    /// <summary>数字项在目录里是 double，落盘字段是 int；四舍五入而不是截断，8.9 → 9 而非 8。</summary>
    private static int ToInt(object? value, int fallback) => value switch
    {
        double number => (int)Math.Round(number, MidpointRounding.AwayFromZero),
        int number => number,
        _ => fallback,
    };

    private static double ToDouble(object? value, double fallback) => value switch
    {
        double number => number,
        int number => number,
        _ => fallback,
    };

    private static bool ToBool(object? value) => value is bool flag && flag;
}
