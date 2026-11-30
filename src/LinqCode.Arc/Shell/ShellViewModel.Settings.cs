using System.ComponentModel;
using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Updates;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Instructions;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Arc.Services.Settings;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;

namespace LinqCode.Arc.Shell;

public sealed partial class ShellViewModel : ObservableObject
{
    // 设置与主题：偏好落位、系统主题、更新提示、启动检查。OnSettingsChanged 是唯一的重放入口。
    public bool ShowSchemaEmpty => Schema is null || Schema.IsEmpty;

    public bool ShowSchemaNotEmpty => !ShowSchemaEmpty;

    /// <summary>壳层开关（换行 / 热重载 / 深色 / 资源管理器显隐）。</summary>
    public ArcShellSettings Settings => Documents.Settings;

    /// <summary>设置快照与落盘；离屏验收不注入，此时界面开关只在本次会话里有效。</summary>
    public ArcPreferencesSession? Preferences { get; }

    /// <summary>
    /// 把启动时读到的偏好灌进壳层开关。主题已由调用方解析成具体明暗，
    /// 这里不回写 <c>Theme</c>，否则「跟随系统」会在第一次启动时被固定成当时的明暗。
    /// </summary>
    public void ApplyPreferences(ArcPreferences preferences, bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        _suppressPreferenceSave = true;
        try
        {
            Settings.WordWrap = preferences.WordWrap;
            Settings.ShowLineNumbers = preferences.ShowLineNumbers;
            Settings.TabSize = preferences.TabSize;
            Settings.UseSpaces = preferences.UseSpaces;
            Settings.HotReload = preferences.HotReload;
            Settings.IsExplorerVisible = preferences.ShowExplorer;
            Settings.IsResultsVisible = preferences.ShowResultsPanel;
            Settings.FontSize = preferences.FontSize;
            Settings.ResultsToGrid = preferences.ResultsToGrid;
            Settings.AutoGenerateHeadings = preferences.AutoGenerateHeadings;
            Settings.ShowStatusBar = preferences.ShowStatusBar;
            Settings.HighlightCurrentLine = preferences.HighlightCurrentLine;
            Settings.ShowWhitespace = preferences.ShowWhitespace;
            Settings.IndentGuides = preferences.IndentGuides;
            Settings.AutoCloseBrackets = preferences.AutoCloseBrackets;
            Settings.DefaultLanguage = QueryLanguageSetting.ToDisplayName(preferences.DefaultLanguage);
            Settings.IsDarkTheme = isDarkTheme;
            ApplyResultDisplayOptions();
        }
        finally
        {
            _suppressPreferenceSave = false;
        }
    }

    /// <summary>
    /// 设置弹窗保存后调用：灌进壳层开关，并把整份偏好落盘一次。
    /// </summary>
    /// <remarks>
    /// 不复用 <see cref="ApplyPreferences"/> 之后逐个开关写回：那样会把「跟随系统」写死成当时的明暗，
    /// 也会因为每个开关各触发一次保存而写四遍盘。这里直接存弹窗给的那份快照，主题字符串原样保留。
    /// </remarks>
    public void ApplySettings(ArcPreferences preferences, bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ApplyPreferences(preferences, isDarkTheme);
        Preferences?.Save(preferences);
    }

    /// <summary>系统主题变化时由界面调用；<c>Theme=system</c> 时跟随，但不把 system 改写成具体值。</summary>
    public void ApplySystemTheme(bool isDarkTheme)
    {
        _suppressPreferenceSave = true;
        try
        {
            Settings.IsDarkTheme = isDarkTheme;
        }
        finally
        {
            _suppressPreferenceSave = false;
        }
    }

    /// <summary>启动时发现的可用更新 / 回滚提示；空表示没有。</summary>
    public string? UpdateNotice
    {
        get => _updateNotice;
        internal set
        {
            if (SetProperty(ref _updateNotice, value))
            {
                RaisePropertyChanged(nameof(HasUpdateNotice));
            }
        }
    }

    public bool HasUpdateNotice => !string.IsNullOrEmpty(_updateNotice);

    /// <summary>启动时静默检查更新：只有发现可安装的新版本才提示，未装配或失败都不打扰。</summary>
    public async Task CheckUpdatesOnStartAsync()
    {
        if (Updates is null)
        {
            return;
        }

        try
        {
            var report = await Updates.CheckAsync().ConfigureAwait(true);
            if (report is { IsValid: true, CanApply: true, Version.Length: > 0 })
            {
                UpdateNotice = ArcLocalizationHub.Current?.Format("Status.UpdateAvailable", report.Version);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 启动检查失败不弹窗：用户可以到「工具 → 检查更新」看逐条原因。
        }
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressPreferenceSave || Preferences is null)
        {
            return;
        }

        // 只有壳层开关值得落盘。
        if (e.PropertyName is not (nameof(ArcShellSettings.WordWrap)
            or nameof(ArcShellSettings.ShowLineNumbers)
            or nameof(ArcShellSettings.TabSize)
            or nameof(ArcShellSettings.UseSpaces)
            or nameof(ArcShellSettings.HotReload)
            or nameof(ArcShellSettings.IsExplorerVisible)
            or nameof(ArcShellSettings.IsResultsVisible)
            or nameof(ArcShellSettings.FontSize)
            or nameof(ArcShellSettings.ResultsToGrid)
            or nameof(ArcShellSettings.AutoGenerateHeadings)
            or nameof(ArcShellSettings.ShowStatusBar)
            or nameof(ArcShellSettings.HighlightCurrentLine)
            or nameof(ArcShellSettings.ShowWhitespace)
            or nameof(ArcShellSettings.IndentGuides)
            or nameof(ArcShellSettings.AutoCloseBrackets)
            or nameof(ArcShellSettings.IsDarkTheme)))
        {
            return;
        }

        ApplyResultDisplayOptions();

        var theme = e.PropertyName == nameof(ArcShellSettings.IsDarkTheme)
            ? Settings.IsDarkTheme ? "dark" : "light"
            : Preferences.Current.Theme;

        Preferences.Save(Preferences.Current with
        {
            Theme = theme,
            WordWrap = Settings.WordWrap,
            ShowLineNumbers = Settings.ShowLineNumbers,
            TabSize = Settings.TabSize,
            UseSpaces = Settings.UseSpaces,
            HotReload = Settings.HotReload,
            ShowExplorer = Settings.IsExplorerVisible,
            ShowResultsPanel = Settings.IsResultsVisible,
            FontSize = Settings.FontSize,
            ResultsToGrid = Settings.ResultsToGrid,
            AutoGenerateHeadings = Settings.AutoGenerateHeadings,
            ShowStatusBar = Settings.ShowStatusBar,
            HighlightCurrentLine = Settings.HighlightCurrentLine,
            ShowWhitespace = Settings.ShowWhitespace,
            IndentGuides = Settings.IndentGuides,
            AutoCloseBrackets = Settings.AutoCloseBrackets,
        });
    }

    /// <summary>把结果展示开关同步到内核静态状态；进程内执行直接读它，进程隔离由每次运行带到宿主。</summary>
    private void ApplyResultDisplayOptions()
    {
        ResultDisplayOptions.ToGrid = Settings.ResultsToGrid;
        ResultDisplayOptions.GenerateHeadings = Settings.AutoGenerateHeadings;
    }
}
