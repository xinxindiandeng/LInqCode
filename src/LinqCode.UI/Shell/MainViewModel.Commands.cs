using System.Windows.Input;
using LinqCode.Core.Settings;
using LinqCode.UI.Commands;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Shell;

/// <summary>菜单/工具栏命令：属性声明与快捷键注册。</summary>
/// <remarks>
/// setter 是 <c>private</c> 而不是 <c>get-only</c>：这些命令在构造函数里接线，
/// 而构造函数为了守住 300 行上限把「接线」那一段切成了 <see cref="WireCommands"/>。
/// <c>{ get; }</c> 只允许在构造函数体内赋值，抽成方法就编译不过（CS0200）；
/// 对类外而言 <c>{ get; private set; } = null!;</c> 与 <c>{ get; }</c> 完全等价。
/// </remarks>
public sealed partial class MainViewModel
{
    public ICommand NewQueryCommand { get; private set; } = null!;

    public ICommand OpenQueryCommand { get; private set; } = null!;

    public ICommand SaveQueryCommand { get; private set; } = null!;

    public ICommand SaveAsQueryCommand { get; private set; } = null!;

    public ICommand RunCommand { get; private set; } = null!;

    public ICommand StartDebugCommand { get; private set; } = null!;

    public ICommand RunToCursorCommand { get; private set; } = null!;

    public ICommand SetNextStatementCommand { get; private set; } = null!;

    public ICommand CancelCommand { get; private set; } = null!;

    public ICommand JumpToExecutionPointCommand { get; private set; } = null!;

    public ICommand RestoreNuGetDependenciesCommand { get; private set; } = null!;

    public ICommand ExitCommand { get; private set; } = null!;

    public ICommand AboutCommand { get; private set; } = null!;

    public ICommand OptionsCommand { get; private set; } = null!;

    public ICommand AddConnectionCommand { get; private set; } = null!;

    public ICommand CreateDatabaseCommand { get; private set; } = null!;

    public ICommand OpenDatabaseCommand { get; private set; } = null!;

    public ICommand OpenDatabaseManagerCommand { get; private set; } = null!;

    public ICommand EditConnectionCommand { get; private set; } = null!;

    public ICommand DeleteConnectionCommand { get; private set; } = null!;

    public ICommand PruneConnectionsCommand { get; private set; } = null!;

    public ICommand RenameConnectionCommand { get; private set; } = null!;

    public ICommand ResetConnectionNameCommand { get; private set; } = null!;

    public ICommand CopyDatabaseNameCommand { get; private set; } = null!;

    public ICommand RefreshSchemaCommand { get; private set; } = null!;

    public ICommand InitializeSampleDatabaseCommand { get; private set; } = null!;

    public ICommand NuGetManagerCommand { get; private set; } = null!;

    public ICommand ReferencesCommand { get; private set; } = null!;

    public ICommand CloseTabCommand { get; private set; } = null!;

    public ICommand NavigateBackCommand { get; private set; } = null!;

    public ICommand NavigateForwardCommand { get; private set; } = null!;

    public ICommand ToggleThemeCommand { get; private set; } = null!;

    public ICommand ToggleResultsPanelCommand { get; private set; } = null!;

    public ICommand SplitResultsVerticallyCommand { get; private set; } = null!;

    public ICommand SplitResultsHorizontallyCommand { get; private set; } = null!;

    public ICommand ToggleResultsFullScreenCommand { get; private set; } = null!;

    public ICommand ShowMyScriptsCommand { get; private set; } = null!;

    public ICommand ShowSamplesCommand { get; private set; } = null!;

    public ICommand OpenScriptsFolderCommand { get; private set; } = null!;

    public ICommand PluginManagerCommand { get; private set; } = null!;

    public ICommand DiagnosticsCommand { get; private set; } = null!;

    public ICommand InstructionAssistantCommand { get; private set; } = null!;

    public ICommand AiAssistantCommand { get; private set; } = null!;

    /// <summary>工具栏“辅助工具”二级菜单：后续新增的独立助手从这里展示。</summary>
    public IReadOnlyList<ToolMenuItem> ToolMenuItems { get; private set; } = null!;

    public ICommand NewQuerySamePropertiesCommand { get; private set; } = null!;

    public ICommand CloseAllTabsCommand { get; private set; } = null!;

    public ICommand CloseUnmodifiedTabsCommand { get; private set; } = null!;

    public ICommand SaveAllCommand { get; private set; } = null!;

    public ICommand RevertCommand { get; private set; } = null!;

    public ICommand RenameQueryCommand { get; private set; } = null!;

    public ICommand OpenContainingFolderCommand { get; private set; } = null!;

    public ICommand ClearResultsCommand { get; private set; } = null!;

    public ICommand CancelAndRunCommand { get; private set; } = null!;

    public ICommand SetLanguageCommand { get; private set; } = null!;

    public ICommand ToggleExplorerCommand { get; private set; } = null!;

    public ICommand IncreaseFontSizeCommand { get; private set; } = null!;

    public ICommand DecreaseFontSizeCommand { get; private set; } = null!;

    public ICommand ResetFontSizeCommand { get; private set; } = null!;

    public ICommand TriggerGcCommand { get; private set; } = null!;

    public ICommand ReflectInILSpyCommand { get; private set; } = null!;

    public ICommand ShowShortcutsCommand { get; private set; } = null!;

    public ICommand HelpCenterCommand { get; private set; } = null!;

    public ICommand HelpCommandLineCommand { get; private set; } = null!;

    public ICommand HelpPrivacyCommand { get; private set; } = null!;

    public ICommand HelpFeedbackCommand { get; private set; } = null!;

    public ICommand ShowCommandPaletteCommand { get; private set; } = null!;

    public ICommand RegexTesterCommand { get; private set; } = null!;

    public ICommand PasswordManagerCommand { get; private set; } = null!;

    public ICommand ProcessMonitorCommand { get; private set; } = null!;

    public ICommand CheckUpdatesCommand { get; private set; } = null!;

}

