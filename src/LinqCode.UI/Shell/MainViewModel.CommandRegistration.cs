using System.Windows.Input;
using LinqCode.Core.Settings;
using LinqCode.UI.Commands;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Shell;

/// <summary>命令注册：把属性里的命令装进 <see cref="Commands"/>，菜单与命令面板共用。</summary>
public partial class MainViewModel
{
    private void RegisterCommands()
    {
        RegisterFileCommands();
        RegisterRunCommands();
        RegisterNavigationAndViewCommands();
        RegisterToolsAndHelpCommands();
        RegisterDebugCommands();
        RegisterSettingsCommands();
    }

    /// <summary>登记一条命令：菜单、快捷键与命令面板共用同一份描述。</summary>
    private void Register(string id, string labelKey, KeyGesture? shortcut, string category, ICommand command) =>
        Commands.Register(new CommandDescriptor(id, labelKey, shortcut, category), command);

    private void RegisterFileCommands()
    {
        Register(CommandIds.NewQuery, "Menu.File.New", new KeyGesture(Key.N, ModifierKeys.Control), "File", NewQueryCommand);
        Register(
            CommandIds.NewQuerySameProperties,
            "Menu.File.NewSameProperties",
            new KeyGesture(Key.N, ModifierKeys.Control | ModifierKeys.Shift),
            "File",
            NewQuerySamePropertiesCommand);
        Register(CommandIds.OpenQuery, "Menu.File.Open", new KeyGesture(Key.O, ModifierKeys.Control), "File", OpenQueryCommand);
        Register(CommandIds.SaveQuery, "Menu.File.Save", new KeyGesture(Key.S, ModifierKeys.Control), "File", SaveQueryCommand);
        Register(
            CommandIds.SaveAsQuery,
            "Menu.File.SaveAs",
            new KeyGesture(Key.S, ModifierKeys.Control | ModifierKeys.Shift),
            "File",
            SaveAsQueryCommand);
        Register(CommandIds.SaveAll, "Menu.File.SaveAll", null, "File", SaveAllCommand);
        Register(CommandIds.Revert, "Menu.File.Revert", null, "File", RevertCommand);
        Register(CommandIds.RenameQuery, "Menu.File.Rename", null, "File", RenameQueryCommand);
        Register(CommandIds.OpenContainingFolder, "Menu.File.OpenContainingFolder", null, "File", OpenContainingFolderCommand);
        Register(CommandIds.CloseTab, "Tab.Close", new KeyGesture(Key.W, ModifierKeys.Control), "File", CloseTabCommand);
        Register(CommandIds.CloseAllTabs, "Menu.File.CloseAll", null, "File", CloseAllTabsCommand);
        Register(CommandIds.CloseUnmodifiedTabs, "Menu.File.CloseUnmodified", null, "File", CloseUnmodifiedTabsCommand);
        Register(CommandIds.Exit, "Menu.File.Exit", null, "File", ExitCommand);
    }

    private void RegisterRunCommands()
    {
        Register(CommandIds.Run, "Menu.Run.Execute", new KeyGesture(Key.F5), "Query", RunCommand);
        Register(
            CommandIds.RunWithoutDebugging,
            "Menu.Debug.RunWithoutDebugging",
            new KeyGesture(Key.F5, ModifierKeys.Control),
            "Query",
            RunCommand);
        Register(CommandIds.Cancel, "Menu.Run.Cancel", new KeyGesture(Key.F6, ModifierKeys.Shift), "Query", CancelCommand);
        Register(CommandIds.CancelAndRun, "Menu.Script.CancelAndRun", null, "Query", CancelAndRunCommand);
        Register(CommandIds.ClearResults, "Menu.Script.ClearResults", null, "Query", ClearResultsCommand);
        Register(CommandIds.TriggerGc, "Menu.Script.TriggerGc", null, "Query", TriggerGcCommand);
    }

    private void RegisterNavigationAndViewCommands()
    {
        Register(CommandIds.NavigateBack, "Menu.Navigate.Back", new KeyGesture(Key.Left, ModifierKeys.Alt), "Navigate", NavigateBackCommand);
        Register(
            CommandIds.NavigateForward,
            "Menu.Navigate.Forward",
            new KeyGesture(Key.Right, ModifierKeys.Alt),
            "Navigate",
            NavigateForwardCommand);
        Register(CommandIds.ShowMyScripts, "Menu.Navigate.MyScripts", null, "Navigate", ShowMyScriptsCommand);
        Register(CommandIds.ShowSamples, "Menu.Navigate.Samples", null, "Navigate", ShowSamplesCommand);
        Register(CommandIds.OpenScriptsFolder, "Explorer.OpenFolder", null, "Navigate", OpenScriptsFolderCommand);
        Register(
            CommandIds.ToggleResultsPanel,
            "Menu.View.HideResults",
            new KeyGesture(Key.R, ModifierKeys.Control),
            "View",
            ToggleResultsPanelCommand);
        Register(CommandIds.ToggleExplorer, "Menu.View.ExplorerMenu", null, "View", ToggleExplorerCommand);
        Register(CommandIds.ToggleTheme, "Status.DarkMode", null, "View", ToggleThemeCommand);
        Register(
            CommandIds.IncreaseFontSize,
            "Menu.View.IncreaseFont",
            new KeyGesture(Key.OemPlus, ModifierKeys.Control),
            "View",
            IncreaseFontSizeCommand);
        Register(
            CommandIds.DecreaseFontSize,
            "Menu.View.DecreaseFont",
            new KeyGesture(Key.OemMinus, ModifierKeys.Control),
            "View",
            DecreaseFontSizeCommand);
        Register(CommandIds.ResetFontSize, "Menu.View.ResetFont", null, "View", ResetFontSizeCommand);
    }

    private void RegisterToolsAndHelpCommands()
    {
        Register(CommandIds.Options, "Menu.Tools.Options", new KeyGesture(Key.OemComma, ModifierKeys.Control), "Tools", OptionsCommand);
        Register(CommandIds.AddConnection, "Schema.AddConnection", null, "Tools", AddConnectionCommand);
        Register(CommandIds.EditConnection, "Schema.EditConnection", null, "Tools", EditConnectionCommand);
        Register(CommandIds.DeleteConnection, "Schema.DeleteConnection", null, "Tools", DeleteConnectionCommand);
        Register(CommandIds.PruneConnections, "Schema.PruneMissing", null, "Tools", PruneConnectionsCommand);
        Register(CommandIds.RefreshSchema, "Schema.Refresh", null, "Tools", RefreshSchemaCommand);
        Register(CommandIds.PluginManager, "Menu.Tools.Plugins", null, "Tools", PluginManagerCommand);
        Register(CommandIds.Diagnostics, "Menu.Tools.Diagnostics", null, "Tools", DiagnosticsCommand);
        Register(CommandIds.RegexTester, "Menu.Tools.Regex", null, "Tools", RegexTesterCommand);
        Register(CommandIds.PasswordManager, "Menu.Tools.Password", null, "Tools", PasswordManagerCommand);
        Register(CommandIds.ProcessMonitor, "Menu.Tools.ProcessMonitor", null, "Tools", ProcessMonitorCommand);
        Register(
            CommandIds.InstructionAssistant,
            "Menu.Tools.InstructionAssistant",
            new KeyGesture(Key.I, ModifierKeys.Control | ModifierKeys.Alt),
            "Tools",
            InstructionAssistantCommand);
        Register(
            CommandIds.AiAssistant,
            "Menu.AI.Assistant",
            new KeyGesture(Key.A, ModifierKeys.Control | ModifierKeys.Alt),
            "Tools",
            AiAssistantCommand);
        Register(
            CommandIds.ShowCommandPalette,
            "Menu.Tools.CommandPalette",
            new KeyGesture(Key.P, ModifierKeys.Control | ModifierKeys.Shift),
            "Tools",
            ShowCommandPaletteCommand);
        Register(CommandIds.ShowShortcuts, "Menu.Help.Shortcuts", null, "Help", ShowShortcutsCommand);
        Register(CommandIds.HelpCenter, "Menu.Help.Center", null, "Help", HelpCenterCommand);
        Register(CommandIds.HelpCommandLine, "Menu.Help.CommandLine", null, "Help", HelpCommandLineCommand);
        Register(CommandIds.HelpPrivacy, "Menu.Help.Privacy", null, "Help", HelpPrivacyCommand);
        Register(CommandIds.HelpFeedback, "Menu.Help.Feedback", null, "Help", HelpFeedbackCommand);
        Register(CommandIds.CheckUpdates, "Menu.Help.CheckUpdates", null, "Help", CheckUpdatesCommand);
        Register(CommandIds.About, "Menu.Help.About", null, "Help", AboutCommand);
    }

    private void RegisterDebugCommands()
    {
        Register(CommandIds.DebugStart, "Menu.Debug.Start", new KeyGesture(Key.F5, ModifierKeys.Alt), "Debug", StartDebugCommand);
        Register(CommandIds.DebugContinue, "Menu.Debug.Continue", null, "Debug", Debugger.ContinueCommand);
        Register(CommandIds.DebugPause, "Menu.Debug.Pause", null, "Debug", Debugger.PauseCommand);
        Register(CommandIds.DebugStepOver, "Menu.Debug.StepOver", new KeyGesture(Key.F10), "Debug", Debugger.StepOverCommand);
        Register(CommandIds.DebugStepInto, "Menu.Debug.StepInto", new KeyGesture(Key.F11), "Debug", Debugger.StepIntoCommand);
        Register(CommandIds.DebugStepOut, "Menu.Debug.StepOut", new KeyGesture(Key.F11, ModifierKeys.Shift), "Debug", Debugger.StepOutCommand);
        Register(
            CommandIds.DebugRunToCursor,
            "Menu.Debug.RunToCursor",
            new KeyGesture(Key.F10, ModifierKeys.Control),
            "Debug",
            RunToCursorCommand);
        Register(
            CommandIds.DebugSetNextStatement,
            "Menu.Debug.SetNextStatement",
            new KeyGesture(Key.F10, ModifierKeys.Control | ModifierKeys.Shift),
            "Debug",
            SetNextStatementCommand);
        Register(CommandIds.DebugStop, "Menu.Debug.Stop", new KeyGesture(Key.F5, ModifierKeys.Shift), "Debug", Debugger.StopCommand);
        Commands.RegisterEditorCommands();
    }

    /// <summary>把设置目录的每一项都登记进命令面板：选中即打开设置并预填该项标题。</summary>
    private void RegisterSettingsCommands()
    {
        var prefix = _localizer["Tools.SettingsPrefix"];
        foreach (var item in SettingsCatalog.AllItems)
        {
            var label = _localizer[item.LabelKey];
            Commands.Register(
                new CommandDescriptor(
                    "settings." + item.Key,
                    item.LabelKey,
                    null,
                    "Settings",
                    IsVisible: true,
                    IsGlobal: true,
                    Label: prefix + "：" + label),
                new RelayCommand(() => _shell.ShowOptions(label)));
        }
    }
}

