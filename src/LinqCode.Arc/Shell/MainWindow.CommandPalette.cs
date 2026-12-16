using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using LinqCode.Arc.Dialogs;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;

namespace LinqCode.Arc.Shell;

// 全局搜索与命令面板共用菜单背后的处理器，不另行维护一套命令对象。
public partial class MainWindow
{
    private void OnGlobalSearchKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                ShowCommandPalette(GlobalSearch.Text?.Trim());
                e.Handled = true;
                break;
            case Key.Escape:
                GlobalSearch.Text = string.Empty;
                e.Handled = true;
                break;
        }
    }

    private void OnGlobalSearchTextChanged(object? sender, TextChangedEventArgs e) => UpdateGlobalSearchChrome();

    private void OnClearGlobalSearchClick(object? sender, RoutedEventArgs e)
    {
        GlobalSearch.Text = string.Empty;
        GlobalSearch.Focus();
    }

    private void UpdateGlobalSearchChrome()
    {
        if (GlobalSearch.Text is null || ClearSearchButton is null || GlobalSearchPlaceholder is null || GlobalSearchShortcut is null)
        {
            return;
        }

        var hasText = GlobalSearch.Text.Length > 0;
        ClearSearchButton.IsVisible = hasText;
        GlobalSearchPlaceholder.IsVisible = !hasText;
        GlobalSearchShortcut.IsVisible = !hasText;
    }

    private bool IsGlobalSearchFocused()
    {
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        return GlobalSearch.IsFocused
            || (focused is Visual visual
                && visual.GetSelfAndVisualAncestors().Any(ancestor => ancestor == GlobalSearch));
    }

    // ------------------------------------------------------------------ 命令面板

    private void OnCommandPaletteClick(object? sender, RoutedEventArgs e) => ShowCommandPalette();

    private void ShowCommandPalette(string? initialQuery = null) =>
        _ = new CommandPaletteDialog(CreatePaletteCommands(), initialQuery).ShowDialog(this);

    /// <summary>
    /// 命令面板的数据源：覆盖 WPF 命令注册表与 Arc 菜单的主要动作，处理器与菜单共用。
    /// </summary>
    private IReadOnlyList<PaletteCommand> CreatePaletteCommands()
    {
        static string T(string key, string fallback) => ArcLocalizationHub.Current?[key] ?? fallback;

        static Action Click(Action<object?, RoutedEventArgs> handler) =>
            () => handler(null, new RoutedEventArgs());

        Action Pane(Action<DocumentPane> action) => () =>
        {
            if (ActiveDocumentPane() is { } pane)
            {
                action(pane);
            }
        };

        Action Document(Action<ArcDocument> action) => () =>
        {
            if (_shell?.Documents.SelectedDocument is { } document)
            {
                action(document);
            }
        };

        Action Toggle(Action<ArcShellSettings> apply) => () =>
        {
            if (_shell?.Settings is { } settings)
            {
                apply(settings);
            }
        };

        Action Scroll(ResultScrollAction action) => () => ActiveOutputPane()?.ScrollResults(action);

        Action Nest(int level) => Document(document => _ = ApplyResultsNestingAsync(document, level));

        return
        [
            // File
            new(T("Menu.File.New", "新建查询"), "Ctrl+N", () => _shell?.Documents.NewDocumentCommand.Execute(null)),
            new(T("Menu.File.NewSameProperties", "新建同类查询"), "Ctrl+Shift+N", () => _shell?.Documents.NewDocumentSamePropertiesCommand.Execute(null)),
            new(T("Menu.File.Open", "打开查询"), "Ctrl+O", Click(OnOpenClick)),
            new(T("Menu.File.Save", "保存"), "Ctrl+S", () => _ = SaveSelectedAsync(saveAs: false)),
            new(T("Menu.File.SaveAs", "另存为"), "Ctrl+Shift+S", () => _ = SaveSelectedAsync(saveAs: true)),
            new(T("Menu.File.SaveAll", "保存全部"), "", Click(OnSaveAllClick)),
            new(T("Menu.File.Revert", "重新加载"), "", Click(OnRevertClick)),
            new(T("Menu.File.Rename", "重命名"), "", Click(OnRenameClick)),
            new(T("Menu.File.OpenContainingFolder", "打开所在文件夹"), "", Click(OnOpenContainingFolderClick)),
            new(T("Menu.File.Close", "关闭"), "Ctrl+W", () => _shell?.Documents.CloseDocumentCommand.Execute(null)),
            new(T("Menu.File.CloseAll", "关闭全部"), "", Click(OnCloseAllClick)),
            new(T("Menu.File.CloseUnmodified", "关闭未修改"), "", Click(OnCloseUnmodifiedClick)),
            new(T("Menu.File.Exit", "退出"), "", Click(OnExitClick)),

            // Edit
            new(T("Menu.Edit.Undo", "撤销"), "Ctrl+Z", Pane(pane => pane.Undo())),
            new(T("Menu.Edit.Redo", "重做"), "Ctrl+Y", Pane(pane => pane.Redo())),
            new(T("Menu.Edit.Cut", "剪切"), "Ctrl+X", Pane(pane => pane.Cut())),
            new(T("Menu.Edit.Copy", "复制"), "Ctrl+C", Pane(pane => pane.Copy())),
            new(T("Menu.Edit.CopyMarkdown", "复制为 Markdown"), "", Click(OnCopyMarkdownClick)),
            new(T("Menu.Edit.CopyFilePath", "复制文件路径"), "", Click(OnCopyFilePathClick)),
            new(T("Menu.Edit.Paste", "粘贴"), "Ctrl+V", Pane(pane => pane.Paste())),
            new(T("Menu.Edit.PasteEscaped", "粘贴为转义字符串"), "", Click(OnPasteEscapedClick)),
            new(T("Menu.Edit.SelectAll", "全选"), "Ctrl+A", Pane(pane => pane.SelectAll())),
            new(T("Menu.Edit.Find", "查找"), "Ctrl+F", Pane(pane => pane.OpenFind())),
            new(T("Menu.Edit.FindNext", "查找下一个"), "F3", Pane(pane => pane.FindNext(forward: true))),
            new(T("Menu.Edit.FindPrevious", "查找上一个"), "Shift+F3", Pane(pane => pane.FindNext(forward: false))),
            new(T("Menu.Edit.Replace", "替换"), "Ctrl+H", Pane(pane => pane.OpenReplace())),
            new(T("Menu.Edit.DuplicateLine", "复制当前行"), "Ctrl+D", Pane(pane => pane.DuplicateSelectedLines())),
            new(T("Menu.Edit.MoveLineUp", "上移行"), "Alt+Up", Pane(pane => pane.MoveSelectedLines(-1))),
            new(T("Menu.Edit.MoveLineDown", "下移行"), "Alt+Down", Pane(pane => pane.MoveSelectedLines(1))),
            new(T("Menu.Edit.FormatDocument", "格式化文档"), "Ctrl+Shift+F", () => _ = ActiveDocumentPane()?.FormatDocumentAsync()),
            new(T("Menu.Edit.CodeFix", "代码修复"), "Ctrl+.", () => _ = ActiveDocumentPane()?.ShowCodeFixesAsync()),
            new(T("Menu.Edit.InsertSnippet", "插入片段"), "Ctrl+K", () => _ = ActiveDocumentPane()?.InsertSnippetAsync()),
            new(T("Menu.Edit.SurroundWith", "包围选区"), "Ctrl+Shift+K", () => _ = ActiveDocumentPane()?.SurroundWithSnippetAsync()),
            new(T("Menu.Edit.ManageSnippets", "管理片段"), "", () => _ = ActiveDocumentPane()?.ManageSnippetsAsync()),
            new(T("Menu.Edit.ToggleComment", "切换注释"), "Ctrl+/", Pane(pane => pane.ToggleComment())),
            new(T("Menu.Edit.Comment", "注释"), "", Pane(pane => pane.CommentLines())),
            new(T("Menu.Edit.Uncomment", "取消注释"), "", Pane(pane => pane.UncommentLines())),
            new(T("Menu.Edit.Bracify", "添加花括号"), "Ctrl+B", Pane(pane => pane.BracifyLines())),

            // Navigate
            new(T("Menu.Navigate.Back", "后退"), "Alt+Left", Pane(pane => pane.NavigateBack())),
            new(T("Menu.Navigate.Forward", "前进"), "Alt+Right", Pane(pane => pane.NavigateForward())),
            new(T("Menu.Navigate.GoToLine", "转到行"), "Ctrl+G", Click(OnGoToLineClick)),
            new(T("Menu.Navigate.GoToDefinition", "转到定义"), "F12", () => _ = (ActiveDocumentPane()?.GoToDefinitionAsync() ?? Task.CompletedTask)),
            new(T("Menu.Navigate.FindReferences", "查找引用"), "Shift+F12", () => _ = (ActiveDocumentPane()?.FindReferencesAsync() ?? Task.CompletedTask)),
            new(T("Menu.Navigate.GoToMember", "转到成员"), "Ctrl+Shift+M", () => _ = (ActiveDocumentPane()?.GoToMemberAsync() ?? Task.CompletedTask)),
            new(T("Menu.Navigate.GoToNextMember", "下一个成员"), "Ctrl+Shift+Down", () => _ = (ActiveDocumentPane()?.GoToNextMemberAsync() ?? Task.CompletedTask)),
            new(T("Menu.Navigate.GoToPreviousMember", "上一个成员"), "Ctrl+Shift+Up", () => _ = (ActiveDocumentPane()?.GoToPreviousMemberAsync() ?? Task.CompletedTask)),
            new(T("Menu.Navigate.GoToMatchingBracket", "转到匹配括号"), "Ctrl+]", Pane(pane => pane.GoToMatchingBracket())),
            new(T("Menu.Navigate.GoToNextError", "下一个错误"), "F8", () => _ = (ActiveDocumentPane()?.GoToNextErrorAsync() ?? Task.CompletedTask)),
            new(T("Menu.Navigate.GoToPreviousError", "上一个错误"), "Shift+F8", () => _ = (ActiveDocumentPane()?.GoToPreviousErrorAsync() ?? Task.CompletedTask)),
            new(T("Menu.Bookmarks.Toggle", "切换书签"), "Ctrl+F2", Pane(pane => pane.ToggleBookmark())),
            new(T("Menu.Bookmarks.Next", "下一个书签"), "Ctrl+Shift+F2", Pane(pane => pane.GoToNextBookmark())),
            new(T("Menu.Bookmarks.Previous", "上一个书签"), "Ctrl+Alt+F2", Pane(pane => pane.GoToPreviousBookmark())),
            new(T("Menu.Bookmarks.ClearAll", "清除全部书签"), "", Pane(pane => pane.ClearBookmarks())),
            new(T("Menu.Navigate.MyScripts", "我的脚本"), "", () => _shell?.ShowMyScriptsCommand.Execute(null)),
            new(T("Menu.Navigate.Samples", "示例"), "", () => _shell?.ShowSamplesCommand.Execute(null)),
            new(T("Explorer.OpenFolder", "打开脚本文件夹"), "", Click(OnOpenScriptsFolderClick)),

            // View
            new(T("Menu.View.Results", "结果面板"), "Ctrl+R", () => _shell?.ToggleResultsCommand.Execute(null)),
            new(T("Menu.View.SplitResultsVertically", "垂直拆分结果"), "", () => _shell?.Documents.SelectedDocument?.SplitResultsVerticallyCommand.Execute(null)),
            new(T("Menu.View.SplitResultsHorizontally", "水平拆分结果"), "", () => _shell?.Documents.SelectedDocument?.SplitResultsHorizontallyCommand.Execute(null)),
            new(T("Menu.View.ResultsFullScreen", "结果全屏"), "", () => _shell?.Documents.SelectedDocument?.ToggleResultsFullScreenCommand.Execute(null)),
            new(T("Menu.View.AutoScrollResults", "自动滚动结果"), "", () => { if (ActiveOutputPane() is { } output) output.AutoScrollToEnd = !output.AutoScrollToEnd; }),
            new(T("Menu.View.NestingResults", "展开全部嵌套结果"), "", Nest(ResultNesting.ShowAll)),
            new(T("Results.ExportChartSvg", "导出图表 SVG"), "", () => _ = ActiveOutputPane()?.ExportChartsAsync()),
            new(T("Results.ExportChartPng", "导出图表 PNG"), "", () => _ = ActiveOutputPane()?.ExportChartsPngAsync()),
            new(T("Results.ExportHtml", "导出 HTML"), "", () => _ = ActiveOutputPane()?.ExportResultsHtmlAsync()),
            new(T("Results.CopyRichText", "复制富文本"), "", () => _ = ActiveOutputPane()?.CopyResultsRichTextAsync()),
            new(T("Menu.View.Explorer", "资源管理器"), "", Toggle(s => s.IsExplorerVisible = !s.IsExplorerVisible)),
            new(T("Status.WordWrap", "自动换行"), "", Toggle(s => s.WordWrap = !s.WordWrap)),
            new(T("Status.HotReload", "热重载"), "", Toggle(s => s.HotReload = !s.HotReload)),
            new(T("Menu.View.ResultsToGrid", "结果表格显示"), "", Toggle(s => s.ResultsToGrid = !s.ResultsToGrid)),
            new(T("Menu.View.AutoGenerateHeadings", "自动生成标题"), "", Toggle(s => s.AutoGenerateHeadings = !s.AutoGenerateHeadings)),
            new(T("Menu.View.UndockResults", "取消停靠结果"), "", Click(OnUndockResultsClick)),
            new(T("Status.DarkMode", "深色主题"), "", Toggle(s => s.IsDarkTheme = !s.IsDarkTheme)),
            new(T("Menu.View.IncreaseFont", "放大字号"), "Ctrl+OemPlus", () => _shell?.IncreaseFontSizeCommand.Execute(null)),
            new(T("Menu.View.DecreaseFont", "缩小字号"), "Ctrl+OemMinus", () => _shell?.DecreaseFontSizeCommand.Execute(null)),
            new(T("Menu.View.ResetFont", "重置字号"), "", () => _shell?.ResetFontSizeCommand.Execute(null)),
            new(T("Menu.View.Scroll.LineUp", "结果上滚一行"), "", Scroll(ResultScrollAction.LineUp)),
            new(T("Menu.View.Scroll.LineDown", "结果下滚一行"), "", Scroll(ResultScrollAction.LineDown)),
            new(T("Menu.View.Scroll.PageUp", "结果上翻一页"), "", Scroll(ResultScrollAction.PageUp)),
            new(T("Menu.View.Scroll.PageDown", "结果下翻一页"), "", Scroll(ResultScrollAction.PageDown)),
            new(T("Menu.View.Scroll.ToStart", "结果跳到开头"), "", Scroll(ResultScrollAction.ToStart)),
            new(T("Menu.View.Scroll.ToEnd", "结果跳到末尾"), "", Scroll(ResultScrollAction.ToEnd)),

            // Script
            new(T("Menu.Run.Execute", "运行"), "F5", RunOrContinue),
            new(T("Menu.Debug.RunWithoutDebugging", "不调试运行"), "Ctrl+F5", Document(d => d.RunCommand.Execute(null))),
            new(T("Menu.Script.ExecuteSelection", "运行选中代码"), "Ctrl+Shift+Enter", Click(OnExecuteSelectionClick)),
            new(T("Menu.Script.BenchmarkSelected", "基准所选代码"), "", Click(OnBenchmarkSelectionClick)),
            new(T("Menu.Run.Cancel", "取消运行"), "Shift+F6", Document(d => d.CancelCommand.Execute(null))),
            new(T("Menu.Script.CancelAndRun", "取消并重新运行"), "", Click(OnCancelAndRunClick)),
            new(T("Menu.Run.CancelAll", "取消所有脚本"), "", Click(OnCancelAllScriptsClick)),
            new(T("Menu.Script.Language", "语言") + "：" + T("Menu.Script.Language.Program", "C# Program"), "", Document(d => d.Language = "C# Program")),
            new(T("Menu.Script.Language", "语言") + "：" + T("Menu.Script.Language.Statements", "C# Statement(s)"), "", Document(d => d.Language = "C# Statement(s)")),
            new(T("Menu.Script.Language", "语言") + "：" + T("Menu.Script.Language.Expression", "C# Expression"), "", Document(d => d.Language = "C# Expression")),
            new(T("Menu.Script.Language", "语言") + "：" + T("Menu.Script.Language.Sql", "SQL"), "", Document(d => d.Language = "SQL")),
            new(T("Menu.Script.References", "引用与属性"), "F4", Click(OnReferencesClick)),
            new(T("Menu.Script.NuGet", "NuGet 包"), "", Click(OnNuGetManagerClick)),
            new(T("Menu.Script.ClearResults", "清除结果"), "", Click(OnClearResultsClick)),
            new(T("Menu.Script.TriggerGc", "触发 GC"), "", () => _shell?.TriggerGcCommand.Execute(null)),
            new(T("Menu.Script.RestoreNuGet", "还原 NuGet 依赖"), "", Click(OnRestoreNuGetClick)),
            new(T("Menu.Script.JumpToExecutionPoint", "跳到执行点"), "", Click(OnJumpToExecutionPointClick)),
            new(T("Menu.Script.MyExtensions", "My Extensions"), "", Click(OnEditMyExtensionsClick)),
            new(T("Menu.Script.AddXunit", "添加 XUnit 支持"), "", Click(OnAddXunitSupportClick)),
            new(T("Menu.Script.RunXunit", "运行 XUnit 测试"), "", Click(OnRunXunitTestsClick)),
            new(T("Menu.Script.ILSpy", "在 ILSpy 中查看"), "Shift+Alt+R", Click(OnReflectInILSpyClick)),

            // Debug
            new(T("Menu.Debug.Start", "开始调试"), "Alt+F5", Click(OnDebugStartClick)),
            new(T("Menu.Debug.Continue", "继续"), "F5", Document(d => d.Debug.ContinueCommand.Execute(null))),
            new(T("Menu.Debug.Pause", "暂停"), "", Document(d => d.Debug.PauseCommand.Execute(null))),
            new(T("Menu.Debug.StepOver", "单步跳过"), "F10", Document(d => d.Debug.StepOverCommand.Execute(null))),
            new(T("Menu.Debug.StepInto", "单步进入"), "F11", Document(d => d.Debug.StepIntoCommand.Execute(null))),
            new(T("Menu.Debug.StepOut", "单步跳出"), "Shift+F11", Document(d => d.Debug.StepOutCommand.Execute(null))),
            new(T("Menu.Debug.Stop", "停止调试"), "Shift+F5", Document(d => d.Debug.StopCommand.Execute(null))),
            new(T("Menu.Debug.ToggleBreakpoint", "切换断点"), "F9", Click(OnToggleBreakpointClick)),
            new(T("Menu.Debug.EnableAllBreakpoints", "启用全部断点"), "", Click(OnEnableAllBreakpointsClick)),
            new(T("Menu.Debug.DisableAllBreakpoints", "禁用全部断点"), "", Click(OnDisableAllBreakpointsClick)),
            new(T("Menu.Debug.ClearAllBreakpoints", "清除全部断点"), "", Click(OnClearAllBreakpointsClick)),
            new(T("Menu.Debug.RunToCursor", "运行到光标"), "Ctrl+F10", Click(OnRunToCursorClick)),
            new(T("Menu.Debug.RunToCursorNoBreakpoints", "运行到光标（忽略断点）"), "", Click(OnRunToCursorNoBreakpointsClick)),
            new(T("Menu.Debug.SetNextStatement", "设置下一语句"), "Ctrl+Shift+F10", Click(OnSetNextStatementClick)),
            new(T("Menu.Debug.BreakOnThrow", "抛出异常时中断"), "", Document(d => d.Debug.BreakOnThrow = !d.Debug.BreakOnThrow)),
            new(T("Menu.Debug.BreakOnUnhandled", "未处理异常时中断"), "", Document(d => d.Debug.BreakOnUnhandled = !d.Debug.BreakOnUnhandled)),

            // Tools
            new(T("Menu.Tools.CommandPalette", "命令面板"), "Ctrl+Shift+P", Click(OnCommandPaletteClick)),
            new(T("Menu.Tools.Options", "设置"), "Ctrl+OemComma", Click(OnOptionsClick)),
            new(T("Menu.Tools.InstructionAssistant", "指令助手"), "Ctrl+Alt+I", Click(OnInstructionAssistantClick)),
            new(T("Schema.NewDatabase", "新建数据库"), "", Click(OnNewDatabaseClick)),
            new(T("Schema.OpenDatabase", "打开数据库"), "", Click(OnOpenDatabaseClick)),
            new(T("Schema.AddConnection", "新建连接"), "", Click(OnAddConnectionClick)),
            new(T("Schema.EditConnection", "编辑连接"), "", Click(OnEditConnectionClick)),
            new(T("Schema.DeleteConnection", "删除连接"), "", Click(OnDeleteConnectionClick)),
            new(T("Schema.Manage", "连接管理"), "", Click(OnManageConnectionsClick)),
            new(T("Schema.ManagerTitle", "数据库管理"), "", Click(OnOpenDatabaseManagerClick)),
            new(T("Schema.NewTable", "新建表"), "", Click(OnNewTableClick)),
            new(T("Schema.Refresh", "刷新架构"), "", Click(OnRefreshSchemaClick)),
            new(T("Menu.Tools.RescanPlugins", "重新扫描插件"), "", Click(OnReloadPluginsClick)),
            new(T("Menu.Tools.Regex", "正则测试"), "", Click(OnRegexTesterClick)),
            new(T("Menu.Tools.Password", "密码管理"), "", Click(OnPasswordManagerClick)),
            new(T("Menu.Tools.ProcessMonitor", "进程监视"), "", Click(OnProcessMonitorClick)),
            new(T("Menu.Tools.Diagnostics", "诊断工具"), "", Click(OnDiagnosticsClick)),

            // AI
            new(T("Menu.AI.Assistant", "AI 助手"), "Ctrl+Alt+A", Click(OnAiAssistantClick)),
            new(T("Menu.AI.FixError", "AI 修复错误"), "", Click(OnAiFixErrorClick)),
            new(T("Menu.AI.SqlToLinq", "SQL 转 LINQ"), "", Click(OnAiSqlToLinqClick)),
            new(T("Menu.AI.LinqToSql", "LINQ 转 SQL"), "", Click(OnAiLinqToSqlClick)),

            // Help
            new(T("Menu.Help.SearchAll", "搜索全部"), "", Click(OnCommandPaletteClick)),
            new(T("Menu.Help.Center", "帮助中心"), "", Click(OnHelpCenterClick)),
            new(T("Menu.Help.CommandLine", "命令行帮助"), "", Click(OnHelpCommandLineClick)),
            new(T("Menu.Help.Privacy", "隐私说明"), "", Click(OnHelpPrivacyClick)),
            new(T("Menu.Help.CheckUpdates", "检查更新"), "", Click(OnCheckUpdatesClick)),
            new(T("Menu.Help.Shortcuts", "键盘快捷键"), "", Click(OnShortcutsClick)),
            new(T("Menu.Help.Feedback", "反馈"), "", Click(OnHelpFeedbackClick)),
            new(T("Menu.Help.About", "关于"), "", Click(OnAboutClick)),

            // 功能搜索：把设置目录的每条也混进来，选中后打开设置并预填该项标题。
            .. SettingsCatalog.AllItems.Select(item =>
            {
                var label = ArcLocalizationHub.Current?[item.LabelKey] ?? item.LabelKey;
                return new PaletteCommand(
                    T("Tools.SettingsPrefix", "设置") + "：" + label,
                    string.Empty,
                    () => OpenSettings(label));
            }),
        ];
    }
}
