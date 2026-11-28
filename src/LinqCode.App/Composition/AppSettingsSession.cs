using LinqCode.Runtime.Settings;
using LinqCode.UI.Dialogs;

namespace LinqCode.App.Composition;

/// <summary>持有当前设置快照，并把界面可改的偏好写回 settings.json；其余字段保持原值。</summary>
/// <remarks>
/// 设置弹窗只认识 <see cref="UiPreferences"/>，这里负责与 <see cref="AppSettings"/> 互转：
/// 读的时候把分散在 Ui / Editor / Execution / Results 里的字段摊平，
/// 写的时候逐节重建——没被界面改到的字段原样带过去，避免「改个字号把连接配置抹了」。
/// </remarks>
public sealed class AppSettingsSession
{
    private readonly SettingsStore _store;

    public AppSettingsSession(SettingsStore store, AppSettings settings, string theme)
    {
        _store = store;
        Current = settings;
        Theme = theme;
    }

    public AppSettings Current { get; private set; }

    public string Theme { get; private set; }

    public UiPreferences CreatePreferences() => new()
    {
        Culture = Current.Ui.Culture,
        ProcessIsolation = Current.Execution.ProcessIsolation,
        SoftCancelMs = Current.Execution.SoftCancelMs,
        HardCancelMs = Current.Execution.HardCancelMs,
        Theme = Theme,
        ShowResultsPanel = Current.Ui.ShowResultsPanel,
        ShowExplorer = Current.Ui.ShowExplorer,
        ShowStatusBar = Current.Ui.ShowStatusBar,
        FontSize = Current.Ui.FontSize,
        WordWrap = Current.Editor.WordWrap,
        ShowLineNumbers = Current.Editor.ShowLineNumbers,
        TabSize = Current.Editor.TabSize,
        UseSpaces = Current.Editor.UseSpaces,
        HotReload = Current.Editor.HotReload,
        DefaultLanguage = Current.Editor.DefaultLanguage,
        HighlightCurrentLine = Current.Editor.HighlightCurrentLine,
        ShowWhitespace = Current.Editor.ShowWhitespace,
        IndentGuides = Current.Editor.IndentGuides,
        AutoCloseBrackets = Current.Editor.AutoCloseBrackets,
        MaxRows = Current.Results.MaxRows,
        MaxDepth = Current.Results.MaxDepth,
        MaxStringLength = Current.Results.MaxStringLength,
        ResultsToGrid = Current.Results.ToGrid,
        AutoGenerateHeadings = Current.Results.AutoGenerateHeadings,
        RecentLimit = Current.Files.RecentLimit,
        AutoSaveSeconds = Current.Files.AutoSaveSeconds,
        CheckOnStart = Current.Updates.CheckOnStart,
    };

    public void SavePreferences(UiPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        Theme = preferences.Theme;

        Current = new AppSettings
        {
            Version = Current.Version,
            Ui = new UiSettings
            {
                Culture = preferences.Culture,
                Theme = preferences.Theme,
                FontSize = preferences.FontSize,
                RestoreLayout = Current.Ui.RestoreLayout,
                ShowResultsPanel = preferences.ShowResultsPanel,
                ShowExplorer = preferences.ShowExplorer,
                ShowStatusBar = preferences.ShowStatusBar,
                Extra = Current.Ui.Extra,
            },
            Execution = new ExecutionSettings
            {
                Isolation = preferences.ProcessIsolation ? "process" : "inproc",
                SoftCancelMs = preferences.SoftCancelMs,
                HardCancelMs = preferences.HardCancelMs,
                HostWarmCount = Current.Execution.HostWarmCount,
                Extra = Current.Execution.Extra,
            },
            Editor = new EditorSettings
            {
                FontFamily = Current.Editor.FontFamily,
                TabSize = preferences.TabSize,
                UseSpaces = preferences.UseSpaces,
                ShowLineNumbers = preferences.ShowLineNumbers,
                WordWrap = preferences.WordWrap,
                HotReload = preferences.HotReload,
                DefaultLanguage = preferences.DefaultLanguage,
                HighlightCurrentLine = preferences.HighlightCurrentLine,
                ShowWhitespace = preferences.ShowWhitespace,
                IndentGuides = preferences.IndentGuides,
                AutoCloseBrackets = preferences.AutoCloseBrackets,
                Extra = Current.Editor.Extra,
            },
            Results = new ResultsSettings
            {
                MaxRows = preferences.MaxRows,
                MaxDepth = preferences.MaxDepth,
                MaxStringLength = preferences.MaxStringLength,
                ToGrid = preferences.ResultsToGrid,
                AutoGenerateHeadings = preferences.AutoGenerateHeadings,
                Extra = Current.Results.Extra,
            },
            Files = new FilesSettings
            {
                AutoSaveSeconds = preferences.AutoSaveSeconds,
                RecentLimit = preferences.RecentLimit,
                Extra = Current.Files.Extra,
            },
            Ai = Current.Ai,
            Updates = new UpdatesSettings
            {
                Channel = Current.Updates.Channel,
                CheckOnStart = preferences.CheckOnStart,
                Extra = Current.Updates.Extra,
            },
            Plugins = Current.Plugins,
            Extra = Current.Extra,
        };
        _store.Save(Current);
    }
}
