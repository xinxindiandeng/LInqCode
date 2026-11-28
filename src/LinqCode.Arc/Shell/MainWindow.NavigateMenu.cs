using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LinqCode.Arc.Assets;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Diagnostics;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Core.Tools;

// TKCode.Arc 里也有 Button（它的设计系统按钮），与 Avalonia.Controls.Button 同名；
// 这里只需要主题接口，用别名引进来，避免每个类型前都写全名。
using ArcAppearance = TKCode.Arc.ArcAppearance;
using ArcTheme = TKCode.Arc.ArcTheme;

namespace LinqCode.Arc.Shell;

public partial class MainWindow
{
    private void OnNavigateBackClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.NavigateBack();

    private void OnNavigateForwardClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.NavigateForward();

    private void OnToggleBookmarkClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ToggleBookmark();

    private void OnNextBookmarkClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.GoToNextBookmark();

    private void OnPreviousBookmarkClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.GoToPreviousBookmark();

    private void OnClearBookmarksClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ClearBookmarks();

    private void OnAddNextOccurrenceClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.AddNextOccurrence();

    private void OnAddAllOccurrencesClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.AddAllOccurrences();

    private void OnMoveLastCursorClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.MoveLastCursorToNext();

    private void OnRemoveLastCursorClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.RemoveLastCursor();

    private void OnToggleFoldClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ToggleFold();

    private void OnFoldTopLevelClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.FoldTopLevel();

    private void OnToggleAllFoldsClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.ToggleAllFolds();

    private void OnFoldToDefinitionsClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.FoldToDefinitions();

    /// <summary>「设置书签 1–9」用一个处理器：Tag 就是编号，省掉 9 个一字不差的回调。</summary>
    private void OnSetBookmarkClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string text } && int.TryParse(text, out var slot))
        {
            ActiveDocumentPane()?.SetBookmark(slot);
        }
    }

    private void OnGoToBookmarkClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string text } && int.TryParse(text, out var slot))
        {
            ActiveDocumentPane()?.GoToBookmark(slot);
        }
    }

    private void OnFindClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.OpenFind();

    private void OnReplaceClick(object? sender, RoutedEventArgs e) => ActiveDocumentPane()?.OpenReplace();

    private void OnFindNextClick(object? sender, RoutedEventArgs e) =>
        ActiveDocumentPane()?.FindNext(forward: true);

    private void OnFindPreviousClick(object? sender, RoutedEventArgs e) =>
        ActiveDocumentPane()?.FindNext(forward: false);

    private async void OnGoToLineClick(object? sender, RoutedEventArgs e) =>
        await GoToLineAsync().ConfigureAwait(true);

    private void OnFormatDocumentClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.FormatDocumentAsync() ?? Task.CompletedTask);

    private void OnShowCodeFixClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.ShowCodeFixesAsync() ?? Task.CompletedTask);

    private void OnInsertSnippetClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.InsertSnippetAsync() ?? Task.CompletedTask);

    private void OnSurroundWithClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.SurroundWithSnippetAsync() ?? Task.CompletedTask);

    private void OnManageSnippetsClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.ManageSnippetsAsync() ?? Task.CompletedTask);

    // ------------------------------------------------------------------ 命令面板

    private void OnCommandPaletteClick(object? sender, RoutedEventArgs e) => ShowCommandPalette();

    private void ShowCommandPalette() =>
        _ = new CommandPaletteDialog(CreatePaletteCommands()).ShowDialog(this);

    /// <summary>
    /// 命令面板的数据源：直接复用菜单项背后的处理器，不另外维护一套命令对象。
    /// </summary>
    private IReadOnlyList<PaletteCommand> CreatePaletteCommands()
    {
        static string T(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

        // 菜单回调签名是 (sender, e)：这里包一层空参数，复用同一批处理器。
        static Action Click(Action<object?, RoutedEventArgs> handler) =>
            () => handler(null, new RoutedEventArgs());

        return
        [
            new(T("Menu.File.Open", "打开查询"), "Ctrl+O", () => _ = OpenViaDialogAsync()),
            new(T("Menu.File.Save", "保存"), "Ctrl+S", () => _ = SaveSelectedAsync(saveAs: false)),
            new(T("Menu.File.SaveAs", "另存为"), "Ctrl+Shift+S", () => _ = SaveSelectedAsync(saveAs: true)),
            new(T("Menu.File.SaveAll", "保存全部"), "", Click(OnSaveAllClick)),
            new(T("Menu.File.Revert", "重新加载"), "", Click(OnRevertClick)),
            new(T("Menu.File.Exit", "退出"), "", Click(OnExitClick)),
            new(T("Menu.Edit.Find", "查找"), "Ctrl+F", () => ActiveDocumentPane()?.OpenFind()),
            new(T("Menu.Edit.Replace", "替换"), "Ctrl+H", () => ActiveDocumentPane()?.OpenReplace()),
            new(T("Menu.Edit.FormatDocument", "格式化文档"), "Ctrl+Shift+F", Click(OnFormatDocumentClick)),
            new(T("Menu.Edit.CodeFix", "代码修复"), "Ctrl+.", Click(OnShowCodeFixClick)),
            new(T("Menu.Edit.InsertSnippet", "插入片段"), "Ctrl+K", Click(OnInsertSnippetClick)),
            new(T("Menu.Edit.SurroundWith", "包围选区"), "Ctrl+Shift+K", Click(OnSurroundWithClick)),
            new(T("Menu.Edit.ManageSnippets", "管理片段"), "", Click(OnManageSnippetsClick)),
            new(T("Menu.Navigate.GoToLine", "转到行"), "Ctrl+G", Click(OnGoToLineClick)),
            new(T("Menu.Navigate.GoToDefinition", "转到定义"), "F12", Click(OnGoToDefinitionClick)),
            new(T("Menu.Navigate.FindReferences", "查找引用"), "Shift+F12", Click(OnFindReferencesClick)),
            new(T("Menu.Navigate.GoToMember", "转到成员"), "Ctrl+Shift+M", Click(OnGoToMemberClick)),
            new(T("Menu.Navigate.GoToNextError", "下一个错误"), "F8", Click(OnGoToNextErrorClick)),
            new(T("Menu.Navigate.GoToPreviousError", "上一个错误"), "Shift+F8", Click(OnGoToPreviousErrorClick)),
            new(T("Menu.Script.ExecuteSelection", "运行选中代码"), "Ctrl+Shift+Enter", Click(OnExecuteSelectionClick)),
            new(T("Menu.Script.References", "引用与属性"), "F4", Click(OnReferencesClick)),
            new(T("Menu.Debug.Start", "开始调试"), "Alt+F5", Click(OnDebugStartClick)),
            new(T("Menu.Debug.ToggleBreakpoint", "切换断点"), "F9", Click(OnToggleBreakpointClick)),
            new(T("Menu.Tools.Options", "设置"), "", Click(OnOptionsClick)),
            new(T("Menu.Help.Shortcuts", "键盘快捷键"), "", Click(OnShortcutsClick)),
            // 功能搜索：把设置目录的每条也混进来，选中后打开设置并预填该项标题。
            .. LinqCode.Core.Settings.SettingsCatalog.AllItems.Select(item =>
            {
                var label = ArcLocalizationHub.Current?[item.LabelKey] ?? item.LabelKey;
                return new PaletteCommand(
                    T("Tools.SettingsPrefix", "设置") + "：" + label,
                    string.Empty,
                    () => OpenSettings(label));
            }),
        ];
    }

    private void OnGoToDefinitionClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToDefinitionAsync() ?? Task.CompletedTask);

    private void OnFindReferencesClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.FindReferencesAsync() ?? Task.CompletedTask);

    private void OnGoToMemberClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToMemberAsync() ?? Task.CompletedTask);

    private void OnGoToMatchingBracketClick(object? sender, RoutedEventArgs e) =>
        ActiveDocumentPane()?.GoToMatchingBracket();

    private void OnGoToNextErrorClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToNextErrorAsync() ?? Task.CompletedTask);

    private void OnGoToPreviousErrorClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToPreviousErrorAsync() ?? Task.CompletedTask);

    private void OnGoToNextMemberClick(object? sender, RoutedEventArgs e) =>
        _ = (ActiveDocumentPane()?.GoToNextMemberAsync() ?? Task.CompletedTask);

}
