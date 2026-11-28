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
    /// <summary>
    /// 命令表：构造时统一接线，执行顺序与原先内联在构造函数里一致。
    /// </summary>
    private void WireCommands(ILocalizer localizer)
    {
        NewQueryCommand = new RelayCommand(NewQuery);
        OpenQueryCommand = new AsyncRelayCommand(_files.OpenViaDialogAsync);
        SaveQueryCommand = new AsyncRelayCommand(_files.SaveAsync);
        SaveAsQueryCommand = new AsyncRelayCommand(_files.SaveAsAsync);
        RunCommand = new AsyncRelayCommand(
            RunOrContinueAsync,
            () => SelectedTab is not null && !IsRunning && (!Debugger.IsActive || Debugger.CanContinue));
        StartDebugCommand = new AsyncRelayCommand(
            () => _debug.StartAsync(),
            () => SelectedTab is not null && !IsRunning && !Debugger.IsActive && Debugger.IsAvailable);
        // 光标行就是状态栏显示的那一个（UpdateCaret 维护），不再另设注入点。
        RunToCursorCommand = new AsyncRelayCommand(
            () => RunToCursorAsync(_caretLine),
            () => SelectedTab is not null
                && !IsRunning
                && Debugger.IsAvailable
                && (!Debugger.IsActive || Debugger.CanContinue));
        // 设置下一语句只有「已暂停 + 适配器支持 gotoTargets」才成立，两条都由视图模型判定；
        // 行号同样取状态栏那个光标行，和运行到光标一个口径。
        SetNextStatementCommand = new AsyncRelayCommand(
            () => Debugger.SetNextStatementAsync(_caretLine),
            () => Debugger.CanSetNextStatement);
        CancelCommand = new AsyncRelayCommand(_run.CancelAsync, () => IsRunning);
        JumpToExecutionPointCommand = new RelayCommand(JumpToExecutionPoint);
        RestoreNuGetDependenciesCommand = new AsyncRelayCommand(
            RestoreNuGetDependenciesAsync,
            () => SelectedTab is not null && _packageRestorer is not null);
        ExitCommand = new RelayCommand(() => Application.Current.Shutdown());
        AboutCommand = new RelayCommand(_shell.ShowAbout);
        OptionsCommand = new RelayCommand(() => _shell.ShowOptions());
        AddConnectionCommand = new RelayCommand(_connections.Add, () => _connections.CanAdd);
        CreateDatabaseCommand = new AsyncRelayCommand(
            _connections.CreateDatabaseAsync,
            () => _connections.CanCreateDatabase);
        OpenDatabaseCommand = new AsyncRelayCommand(
            _connections.OpenDatabaseAsync,
            () => _connections.CanOpenDatabase);
        OpenDatabaseManagerCommand = new AsyncRelayCommand(
            () => ExecuteSchemaCommandAsync(SchemaCommandKind.OpenDatabaseManager, null),
            () => _database.IsAvailable);
        InitializeSampleDatabaseCommand = new RelayCommand(
            InitializeSampleDatabase,
            () => _initializeSampleDatabase is not null);
        NuGetManagerCommand = new RelayCommand(ShowNuGetManager, () => _packageRestorer is not null);
        ReferencesCommand = new RelayCommand(ShowReferences, () => SelectedTab is not null);
        EditConnectionCommand = new RelayCommand(_connections.Edit, () => _connections.CanEdit);
        DeleteConnectionCommand = new AsyncRelayCommand(_connections.DeleteAsync, () => _connections.CanEdit);
        PruneConnectionsCommand = new AsyncRelayCommand(
            _connections.PruneUnreachableAsync,
            () => _connections.CanAdd);
        RenameConnectionCommand = new AsyncRelayCommand(
            _connectionMaintenance.RenameAsync,
            () => _connectionMaintenance.CanUse);
        ResetConnectionNameCommand = new AsyncRelayCommand(
            _connectionMaintenance.ResetNameAsync,
            () => _connectionMaintenance.CanUse);
        CopyDatabaseNameCommand = new RelayCommand(
            _connectionMaintenance.CopyDatabaseName,
            () => _connectionMaintenance.CanUse);
        RefreshSchemaCommand = new RelayCommand(() => SchemaRefreshRequested?.Invoke(this, EventArgs.Empty));
        CloseTabCommand = new RelayCommand<QueryTabViewModel>(_tabs.Close);
        NavigateBackCommand = new RelayCommand(_tabs.NavigateBack, () => _tabs.CanNavigateBack);
        NavigateForwardCommand = new RelayCommand(_tabs.NavigateForward, () => _tabs.CanNavigateForward);
        ToggleThemeCommand = new RelayCommand(_shell.ToggleTheme);
        ToggleResultsPanelCommand = new RelayCommand(_shell.ToggleResultsPanel);

        // 布局三条：状态挂在当前标签上（每个标签各有自己的布局），命令在这里统一转发。
        SplitResultsVerticallyCommand = new RelayCommand(
            () => ToggleResultsSplit(ResultsPaneLayout.SplitVertical),
            () => SelectedTab is not null);
        SplitResultsHorizontallyCommand = new RelayCommand(
            () => ToggleResultsSplit(ResultsPaneLayout.SplitHorizontal),
            () => SelectedTab is not null);
        ToggleResultsFullScreenCommand = new RelayCommand(
            () =>
            {
                if (SelectedTab is { } tab)
                {
                    tab.IsResultsFullScreen = !tab.IsResultsFullScreen;
                }
            },
            () => SelectedTab is not null);
        ShowMyScriptsCommand = new RelayCommand(_shell.ShowMyScripts);
        ShowSamplesCommand = new RelayCommand(_shell.ShowSamplesMenu);
        OpenScriptsFolderCommand = new RelayCommand(_files.OpenScriptsFolder);
        PluginManagerCommand = new RelayCommand(_plugins.ShowManagerDialog, () => _plugins.IsAvailable);
        DiagnosticsCommand = new AsyncRelayCommand(
            _diagnostics.OpenAsync,
            () => _diagnostics.IsAvailable,
            exception => _reporter.Report(exception, new ErrorContext
            {
                Source = ErrorSource.Application,
                ComponentId = "DiagnosticsCommand",
                Operation = "Open",
            }));

        // 独立工具统一走同一份目录：工具栏二级菜单与菜单命令共用启动器，新增助手只需登记目录项。
        var toolCommands = ExternalToolCatalog.All.ToDictionary(
            tool => tool.Id,
            tool => new RelayCommand(() => _tools.Launch(tool)));
        InstructionAssistantCommand = toolCommands[ExternalToolCatalog.InstructionAssistantId];
        AiAssistantCommand = new AsyncRelayCommand(
            OpenAiAssistantAsync,
            null,
            exception => _reporter.Report(exception, new ErrorContext
            {
                Source = ErrorSource.Application,
                ComponentId = "AiAssistant",
                Operation = "Open",
            }));
        ToolMenuItems = ExternalToolCatalog.All
            .Select(tool => new ToolMenuItem(localizer[tool.TitleKey], toolCommands[tool.Id]))
            .ToArray();

        // 菜单栏补齐后新增的命令：文件、编辑、视图、脚本、帮助各一组，均复用已有服务/标签页方法。
        NewQuerySamePropertiesCommand = new RelayCommand(_tabs.NewSameProperties);
        CloseAllTabsCommand = new RelayCommand(_tabs.CloseAll);
        CloseUnmodifiedTabsCommand = new RelayCommand(_tabs.CloseUnmodified, () => Tabs.Count > 0);
        SaveAllCommand = new AsyncRelayCommand(_files.SaveAllAsync, () => Tabs.Count > 0);
        RevertCommand = new RelayCommand(_files.Revert, () => SelectedTab?.FilePath is not null);
        RenameQueryCommand = new RelayCommand(_files.Rename, () => SelectedTab?.FilePath is not null);
        OpenContainingFolderCommand = new RelayCommand(_files.OpenContainingFolder, () => SelectedTab?.FilePath is not null);
        ClearResultsCommand = new RelayCommand(() => SelectedTab?.ClearResults(), () => SelectedTab?.HasResults == true);
        CancelAndRunCommand = new AsyncRelayCommand(_run.CancelAndRunAsync, () => SelectedTab is not null && !Debugger.IsActive);
        SetLanguageCommand = new RelayCommand<string>(
            language => SelectedTab!.Language = language!,
            language => SelectedTab is not null && !string.IsNullOrEmpty(language));
        ToggleExplorerCommand = new RelayCommand(() => IsExplorerVisible = !IsExplorerVisible);
        IncreaseFontSizeCommand = new RelayCommand(() => EditorFontSize += 1);
        DecreaseFontSizeCommand = new RelayCommand(() => EditorFontSize -= 1);
        ResetFontSizeCommand = new RelayCommand(() => EditorFontSize = 13);
        TriggerGcCommand = new RelayCommand(_shell.TriggerGc);
        ReflectInILSpyCommand = new RelayCommand(ReflectInILSpy);
        ShowShortcutsCommand = new RelayCommand(_shell.ShowShortcuts);
        HelpCenterCommand = new RelayCommand(() => _shell.ShowHelp());
        HelpCommandLineCommand = new RelayCommand(() => _shell.ShowHelp("cli"));
        HelpPrivacyCommand = new RelayCommand(() => _shell.ShowHelp("privacy"));
        HelpFeedbackCommand = new RelayCommand(_shell.ShowFeedback);
        ShowCommandPaletteCommand = new RelayCommand(() => _shell.ShowCommandPalette());
        RegexTesterCommand = new RelayCommand(() => OpenTools(ToolsTab.Regex));
        PasswordManagerCommand = new RelayCommand(() => OpenTools(ToolsTab.Password));
        ProcessMonitorCommand = new RelayCommand(() => OpenTools(ToolsTab.Diagnostics));
        CheckUpdatesCommand = new RelayCommand(() => OpenTools(ToolsTab.Updates));
    }

}

