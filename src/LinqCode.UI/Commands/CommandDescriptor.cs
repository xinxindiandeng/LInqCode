using System.Windows.Input;

namespace LinqCode.UI.Commands;

/// <summary>命令元数据；菜单标题、快捷键与可见性都从这里派生。</summary>
/// <param name="Label">命令面板里使用的最终显示名；为空时按 <paramref name="LabelKey"/> 本地化。</param>
public sealed record CommandDescriptor(
    string Id,
    string LabelKey,
    KeyGesture? Shortcut = null,
    string? Category = null,
    bool IsVisible = true,
    bool IsGlobal = true,
    string? Label = null);

/// <summary>命令 ID：菜单、快捷键与命令面板的唯一标识。</summary>
public static class CommandIds
{
    public const string NewQuery = "file.new";
    public const string NewQuerySameProperties = "file.newSameProperties";
    public const string OpenQuery = "file.open";
    public const string SaveQuery = "file.save";
    public const string SaveAsQuery = "file.saveAs";
    public const string SaveAll = "file.saveAll";
    public const string Revert = "file.revert";
    public const string RenameQuery = "file.rename";
    public const string OpenContainingFolder = "file.openContainingFolder";
    public const string CloseAllTabs = "file.closeAll";
    public const string CloseUnmodifiedTabs = "file.closeUnmodified";
    public const string Exit = "file.exit";

    public const string Run = "query.run";
    public const string RunWithoutDebugging = "query.runWithoutDebugging";
    public const string Cancel = "query.cancel";
    public const string CancelAndRun = "query.cancelAndRun";
    public const string CloseTab = "query.close";
    public const string ClearResults = "query.clearResults";
    public const string TriggerGc = "query.triggerGc";

    public const string NavigateBack = "navigate.back";
    public const string NavigateForward = "navigate.forward";
    public const string ShowMyScripts = "navigate.myScripts";
    public const string ShowSamples = "navigate.samples";
    public const string OpenScriptsFolder = "navigate.openScriptsFolder";
    public const string ToggleTheme = "view.toggleTheme";
    public const string ToggleResultsPanel = "view.toggleResultsPanel";
    public const string ToggleExplorer = "view.toggleExplorer";
    public const string IncreaseFontSize = "view.increaseFontSize";
    public const string DecreaseFontSize = "view.decreaseFontSize";
    public const string ResetFontSize = "view.resetFontSize";

    public const string Options = "tools.options";
    public const string AddConnection = "tools.addConnection";
    public const string EditConnection = "tools.editConnection";
    public const string DeleteConnection = "tools.deleteConnection";
    public const string PruneConnections = "tools.pruneConnections";
    public const string RefreshSchema = "tools.refreshSchema";
    public const string PluginManager = "tools.plugins";
    public const string Diagnostics = "tools.diagnostics";
    public const string RegexTester = "tools.regex";
    public const string PasswordManager = "tools.password";
    public const string ProcessMonitor = "tools.processMonitor";
    public const string InstructionAssistant = "tools.instructionAssistant";
    public const string AiAssistant = "ai.open";
    public const string ShowCommandPalette = "tools.commandPalette";
    public const string ShowShortcuts = "help.shortcuts";
    public const string CheckUpdates = "help.checkUpdates";
    public const string About = "help.about";
    public const string HelpCenter = "help.center";
    public const string HelpCommandLine = "help.commandLine";
    public const string HelpPrivacy = "help.privacy";
    public const string HelpFeedback = "help.feedback";

    public const string DebugStart = "debug.start";
    public const string DebugContinue = "debug.continue";
    public const string DebugPause = "debug.pause";
    public const string DebugStepOver = "debug.stepOver";
    public const string DebugStepInto = "debug.stepInto";
    public const string DebugStepOut = "debug.stepOut";
    public const string DebugRunToCursor = "debug.runToCursor";

    public const string DebugSetNextStatement = "debug.setNextStatement";
    public const string DebugStop = "debug.stop";

    // 编辑器命令只有元数据，执行由 CodeEditor 自己处理。
    public const string Completion = "editor.completion";
    public const string Format = "editor.format";
    public const string Rename = "editor.rename";
}
