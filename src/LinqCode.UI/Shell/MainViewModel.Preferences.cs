using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;
using LinqCode.Core.Tools;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Commands;
using LinqCode.UI.Debugging;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Editor;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Schema;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Shell;

public partial class MainViewModel
{
    UiPreferences IShellCommandHost.Preferences => _preferences;

    void IShellCommandHost.SetPreferences(UiPreferences preferences) => _preferences = preferences;

    void IShellCommandHost.ApplyPreferences(UiPreferences preferences) => ApplyPreferences(preferences);

    void IShellCommandHost.NotifyThemeChanged() => OnPropertyChanged(nameof(IsDarkTheme));

    /// <summary>
    /// 把设置弹窗的改动就地生效。只处理「不用重启就能改」的项：
    /// 语言、进程隔离、超时、结果行数上限都在启动时读取，改完由弹窗提示重启。
    /// </summary>
    private void ApplyPreferences(UiPreferences preferences)
    {
        _preferences = preferences;

        // 这四项各有 setter 会自动落盘；这里已经拿到完整快照，静音避免一次应用写四遍盘。
        _suppressPersist = true;
        try
        {
            EditorFontSize = preferences.FontSize;
            WordWrap = preferences.WordWrap;
            ShowLineNumbers = preferences.ShowLineNumbers;
            TabSize = preferences.TabSize;
            UseSpaces = preferences.UseSpaces;
            HotReload = preferences.HotReload;
            ResultsToGrid = preferences.ResultsToGrid;
            AutoGenerateHeadings = preferences.AutoGenerateHeadings;
            ShowResultsPanel = preferences.ShowResultsPanel;
            IsExplorerVisible = preferences.ShowExplorer;
            ShowStatusBar = preferences.ShowStatusBar;
            HighlightCurrentLine = preferences.HighlightCurrentLine;
            ShowWhitespace = preferences.ShowWhitespace;
            IndentGuides = preferences.IndentGuides;
            AutoCloseBrackets = preferences.AutoCloseBrackets;
        }
        finally
        {
            _suppressPersist = false;
        }

        var theme = ThemeManager.Resolve(preferences.Theme);
        if (!string.Equals(ThemeManager.Current, theme, StringComparison.Ordinal))
        {
            ThemeManager.Apply(theme);
            OnPropertyChanged(nameof(IsDarkTheme));
        }
    }

    /// <summary>
    /// 把外观类开关写回 settings.json。
    /// </summary>
    /// <remarks>
    /// 菜单里勾选「自动换行/行号/热重载」和设置弹窗里改，最终都落到同一份配置：
    /// 只让弹窗持久化会出现「菜单里关了、重启又回来」的错觉。
    /// 落盘失败不阻断界面操作，只上报——用户关不掉一个勾选框远比丢一次保存难受。
    /// </remarks>
    private void PersistAppearance()
    {
        if (_suppressPersist || _savePreferences is null)
        {
            return;
        }

        _preferences = _preferences with
        {
            FontSize = EditorFontSize,
            WordWrap = WordWrap,
            ShowLineNumbers = ShowLineNumbers,
            TabSize = TabSize,
            UseSpaces = UseSpaces,
            HotReload = HotReload,
            ResultsToGrid = ResultsToGrid,
            AutoGenerateHeadings = AutoGenerateHeadings,
            ShowResultsPanel = ShowResultsPanel,
            ShowExplorer = IsExplorerVisible,
            ShowStatusBar = ShowStatusBar,
            HighlightCurrentLine = HighlightCurrentLine,
            ShowWhitespace = ShowWhitespace,
            IndentGuides = IndentGuides,
            AutoCloseBrackets = AutoCloseBrackets,
        };

        try
        {
            _savePreferences(_preferences);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _reporter.Report(ex, "SaveAppearance");
        }
    }

}
