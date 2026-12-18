using System.Globalization;
using System.IO;
using System.Xml.Linq;
using LinqCode.Localization;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class LocalizationTests
{
    private static readonly string[] RequiredKeys =
    [
        "Dialog.Close",
        "Dialog.Save",
        "Dialog.Cancel",
        "Dialog.About.Title",
        "Dialog.About.Version",
        "Dialog.Options.Title",
        "Dialog.Options.Language",
        "Dialog.Options.Language.System",
        "Dialog.Options.ProcessIsolation",
        "Dialog.Options.ShowResultsPanel",
        "Dialog.Options.SoftCancelMs",
        "Dialog.Options.HardCancelMs",
        "Dialog.Options.RestartNote",
        "Dialog.Options.InvalidTimeout",
        "Dialog.AI.Mcp",
        "Dialog.AI.Sessions",
        "Dialog.AI.SessionsEmpty",
        "Dialog.AI.SessionNew",
        "Dialog.AI.SessionRename",
        "Dialog.AI.SessionRenameTitle",
        "Dialog.AI.SessionRenamePrompt",
        "Dialog.AI.SessionDelete",
        "Dialog.AI.SessionDeleteTitle",
        "Dialog.AI.SessionDeleteConfirm",
        "Dialog.AI.SessionDeleted",
        "Dialog.AI.SessionRenamed",
        "Dialog.AI.SessionNameRequired",
        "Dialog.AI.SessionUntitled",
        "Dialog.AI.SessionNoDocument",
        "Dialog.AI.SessionItemFormat",
        "Dialog.AI.SessionHeaderFormat",
        "Dialog.AI.InputFooter",
        "Dialog.AI.McpTitle",
        "Dialog.AI.McpHint",
        "Dialog.AI.McpEmpty",
        "Dialog.AI.McpName",
        "Dialog.AI.McpTransport",
        "Dialog.AI.McpCommand",
        "Dialog.AI.McpArguments",
        "Dialog.AI.McpWorkingDirectory",
        "Dialog.AI.McpEndpoint",
        "Dialog.AI.McpToolsTitle",
        "Dialog.AI.McpAdd",
        "Dialog.AI.McpRemove",
        "Dialog.AI.McpTest",
        "Dialog.AI.McpSave",
        "Dialog.AI.McpLoaded",
        "Dialog.AI.McpSaved",
        "Dialog.AI.McpRemoved",
        "Dialog.AI.McpNewHint",
        "Dialog.AI.McpNoSelection",
        "Dialog.AI.McpTesting",
        "Dialog.AI.McpToolCount",
        "Dialog.AI.McpState.Ready",
        "Dialog.AI.McpState.Failed",
        "Dialog.Connection.Title",
        "Dialog.Connection.NewTitle",
        "Dialog.Connection.EditTitle",
        "Dialog.Connection.Name",
        "Dialog.Connection.Driver",
        "Dialog.Connection.ConnectionString",
        "Dialog.Connection.AttachFile",
        "Dialog.Connection.Browse",
        "Dialog.Connection.Password",
        "Dialog.Connection.PasswordHint",
        "Dialog.Connection.Test",
        "Dialog.Connection.Testing",
        "Dialog.Connection.TestSucceeded",
        "Dialog.Connection.TestFailed",
        "Dialog.Connection.NameRequired",
        "Dialog.Connection.DriverRequired",
        "Dialog.Connection.SaveFailed",
        "Dialog.Connection.SecretStoreUnavailable",
        "Schema.Search",
        "Schema.Refresh",
        "Schema.ManagerTitle",
        "Schema.TableManager",
        "Schema.TableSummary",
        "Schema.AddConnection",
        "Schema.EditConnection",
        "Schema.DeleteConnection",
        "Schema.ConfirmDelete",
        "Schema.RenameConnection",
        "Schema.RenamePrompt",
        "Schema.ResetConnectionName",
        "Schema.CopyDatabaseName",
        "Schema.ConnectionRenamed",
        "Schema.DatabaseNameCopied",
        "Schema.NameNotDerivable",
        "Explorer.OpenAndRun",
        "Menu.Script.JumpToExecutionPoint",
        "Menu.Script.RestoreNuGet",
        "Menu.Script.MyExtensionsForScript",
        "Menu.Debug.EnableAllBreakpoints",
        "Menu.Debug.DisableAllBreakpoints",
        "Menu.Debug.ClearAllBreakpoints",
        "Menu.Debug.RunToCursorNoBreakpoints",
        "Menu.Debug.RunToCursorNoBreakpoints.Tip",
        "Menu.Run.CancelAll",
        "Status.NoExecutionPoint",
        "Status.NuGetRestored",
        "Status.NoNuGetReferences",
        "Status.NuGetRestoreFailed",
        "Status.NothingRunning",
        "Status.CancelledScripts",
        "Schema.NoConnection",
        "Schema.NoMatches",
        "Schema.Loading",
        "Schema.Error",
        "Grid.Copy",
        "Grid.Copied",
        "Grid.ExportCsv",
        "Grid.Exported",
        "Grid.Rows",
        "Grid.RowsOfTotal",
        "Grid.Loading",
        "Grid.NoData",
        "Grid.InsertNull",
        "Grid.InsertNewLine",
        "Grid.InsertGuid",
        "Grid.InsertNullNotAllowed",
        "Dialog.Ok",
        "Dialog.Rename.Title",
        "Dialog.Rename.Prompt",
        "Editor.Format",
        "Editor.Completion",
        "Editor.Rename",
        "Editor.QuickInfo",
        "Editor.Diagnostics",
        "Recovery.Title",
        "Recovery.Prompt",
        "Recovery.Restored",
        "Menu.Tools.Plugins",
        "Menu.Plugins.Commands",
        "Dialog.Plugins.Title",
        "Dialog.Plugins.Name",
        "Dialog.Plugins.Id",
        "Dialog.Plugins.Version",
        "Dialog.Plugins.State",
        "Dialog.Plugins.Error",
        "Dialog.Plugins.Refresh",
        "Dialog.Plugins.Enable",
        "Dialog.Plugins.Disable",
        "Dialog.Plugins.Unload",
        "Dialog.Plugins.PermissionTitle",
        "Dialog.Plugins.PermissionIntro",
        "Dialog.Plugins.Permission.FileRead",
        "Dialog.Plugins.Permission.FileWrite",
        "Dialog.Plugins.Permission.Network",
        "Dialog.Plugins.Permission.Process",
        "Dialog.Plugins.Permission.Clipboard",
        "Dialog.Plugins.Allow",
        "Dialog.Plugins.AllowForSession",
        "Dialog.Plugins.Deny",
        "Plugin.InsertTemplate.Hello",
        "Menu.Bookmarks",
        "Menu.Script.ExecuteMain",
        "Menu.Script.BenchmarkSelected",
        "Menu.Script.MyExtensions",
        "Menu.Script.MyExtensions.Tip",
        "Menu.Script.AddXunit",
        "Menu.Script.AddXunit.Tip",
        "Menu.Script.RunXunit",
        "Menu.Script.ILSpy",
        "Menu.Script.ILSpy.Tip",
        "Status.BenchmarkWrapped",
        "Status.MyExtensionsOpened",
        "Status.MyExtensionsFailed",
        "Status.XunitEnabled",
        "Status.ILSpyUnavailable",
        "Status.ILSpyNeedsRun",
        "Status.ILSpyLaunched",
        "Menu.View.ResultsToGrid",
        "Menu.View.AutoGenerateHeadings",
        "Menu.View.UndockResults",
        "Results.ExportHtml",
        "Results.ExportHtml.Tip",
        "Results.FileTypeHtml",
        "Results.FileTypeHtmlArc",
        "Results.HtmlExported",
        "Results.CopyRichText",
        "Results.CopyRichText.Tip",
        "Results.CopiedRichText",
        "Menu.Bookmarks.Toggle",
        "Menu.Bookmarks.Next",
        "Menu.Bookmarks.Previous",
        "Menu.Bookmarks.ClearAll",
        "Menu.Bookmarks.Set",
        "Menu.Bookmarks.GoTo",
        "Menu.Edit.MultiCursor",
        "Menu.Edit.AddNextOccurrence",
        "Menu.Edit.AddAllOccurrences",
        "Menu.Edit.CopyMarkdown",
        "Status.CopiedMarkdown",
        "Status.NothingSelected",
        "Menu.Edit.PasteEscaped",
        "Status.PastedEscaped",
        "Status.ClipboardEmpty",
        "Menu.Edit.CopyFilePath",
        "Status.CopiedFilePath",
        "Status.NoFilePath",
        "Menu.Edit.MoveLastCursor",
        "Menu.Edit.RemoveLastCursor",
        "Menu.Edit.Bracify",
        "Menu.Navigate.FindReferences",
        "Dialog.FindReferences.Title",
        "Dialog.FindReferences.Count",
        "Dialog.FindReferences.Empty",
        "Menu.Navigate.GoToMember",
        "Menu.Navigate.GoToNextMember",
        "Menu.Navigate.GoToPreviousMember",
        "Menu.Navigate.GoToMatchingBracket",
        "Menu.Navigate.GoToNextError",
        "Menu.Navigate.GoToPreviousError",
        "Menu.Edit.CodeFix",
        "Dialog.CodeFix.Title",
        "Dialog.CodeFix.Count",
        "Dialog.CodeFix.QualifyName",
        "Dialog.CodeFix.RemoveUnusedVariable",
        "Dialog.GoToMember.Count",
        "Menu.Edit.Outlining",
        "Menu.Edit.ToggleFold",
        "Menu.Edit.FoldTopLevel",
        "Menu.Edit.ToggleAllFolds",
        "Menu.Edit.FoldToDefinitions",
        "Menu.Edit.Snippets",
        "Menu.Edit.InsertSnippet",
        "Menu.Edit.SurroundWith",
        "Menu.Edit.ManageSnippets",
        "Dialog.Snippet.InsertTitle",
        "Dialog.Snippet.SurroundTitle",
        "Dialog.Snippet.ManagerTitle",
        "Dialog.Snippet.Shortcut",
        "Dialog.Snippet.Description",
        "Dialog.Snippet.Template",
        "Dialog.Snippet.Hint",
        "Dialog.Snippet.MarkerButton",
        "Dialog.Snippet.New",
        "Dialog.Snippet.Save",
        "Dialog.Snippet.Delete",
        "Dialog.Snippet.Count",
        "Dialog.Snippet.Required",
        "Dialog.Snippet.Duplicate",
        "CommandPalette.Placeholder",
        "CommandPalette.Empty",
        "Menu.AI.FixError",
        "Menu.AI.SqlToLinq",
        "Menu.AI.LinqToSql",
        "Ai.Completion.Hint",
        "Ai.Prompt.FixError",
        "Ai.Prompt.ErrorLabel",
        "Ai.Prompt.SqlToLinq",
        "Ai.Prompt.LinqToSql",
        "Ai.Status.NothingToSend",
        "Tools.Title",
        "Tools.Confirm.Title",
        "Tools.SettingsPrefix",
        "Tools.Regex.Title",
        "Tools.Regex.Pattern",
        "Tools.Regex.Input",
        "Tools.Regex.Replacement",
        "Tools.Regex.IgnoreCase",
        "Tools.Regex.Multiline",
        "Tools.Regex.Evaluate",
        "Tools.Regex.Count",
        "Tools.Regex.Replaced",
        "Tools.Password.Title",
        "Tools.Password.Refresh",
        "Tools.Password.Delete",
        "Tools.Password.Hint",
        "Tools.Password.Select",
        "Tools.Password.Confirm",
        "Tools.Password.Cleared",
        "Tools.Password.Empty",
        "Tools.Diagnostics.Title",
        "Tools.Diagnostics.Refresh",
        "Tools.Diagnostics.Kill",
        "Tools.Diagnostics.ShowAll",
        "Tools.Diagnostics.RecentErrors",
        "Tools.Diagnostics.SelectProcess",
        "Tools.Diagnostics.ConfirmKill",
        "Tools.Diagnostics.Killed",
        "Tools.Update.Title",
        "Tools.Update.Check",
        "Tools.Update.Download",
        "Tools.Update.NotConfigured",
        "Tools.Update.Running",
        "Tools.Update.Failed",
        "Menu.Tools.Regex",
        "Menu.Tools.Password",
        "Menu.Tools.ProcessMonitor",
        "Menu.Help.SearchAll",
        "Menu.Help.CheckUpdates",
        "Settings.General.DefaultLanguage",
        "Settings.General.DefaultLanguage.Description",
        "Settings.General.DefaultLanguage.Program",
        "Settings.General.DefaultLanguage.Statements",
        "Settings.General.DefaultLanguage.Expression",
        "Settings.General.DefaultLanguage.Sql",
        "Settings.General.CheckOnStart",
        "Settings.General.CheckOnStart.Description",
        "Settings.General.AutoSaveSeconds",
        "Settings.General.AutoSaveSeconds.Description",
        "Settings.General.RecentLimit",
        "Settings.General.RecentLimit.Description",
        "Settings.Appearance.ShowStatusBar",
        "Settings.Appearance.ShowStatusBar.Description",
        "Settings.Editor.HighlightCurrentLine",
        "Settings.Editor.HighlightCurrentLine.Description",
        "Settings.Editor.ShowWhitespace",
        "Settings.Editor.ShowWhitespace.Description",
        "Settings.Editor.IndentGuides",
        "Settings.Editor.IndentGuides.Description",
        "Settings.Editor.AutoCloseBrackets",
        "Settings.Editor.AutoCloseBrackets.Description",
        "Settings.Results.ToGrid",
        "Settings.Results.ToGrid.Description",
        "Settings.Results.AutoGenerateHeadings",
        "Settings.Results.AutoGenerateHeadings.Description",
        "Settings.Unit.Seconds",
        "Settings.Unit.Files",
        "Status.UpdateAvailable",
        "Status.UpdateRolledBack",
        "Menu.Help.Center",
        "Menu.Help.CommandLine",
        "Menu.Help.Privacy",
        "Menu.Help.Feedback",
        "Dialog.Help.Title",
        "Dialog.Help.SearchWatermark",
        "Dialog.Help.NoResults",
        "Dialog.Feedback.Title",
        "Dialog.Feedback.Intro",
        "Dialog.Feedback.Description",
        "Dialog.Feedback.Report",
        "Dialog.Feedback.Copy",
        "Dialog.Feedback.Copied",
        "Dialog.Feedback.Save",
        "Dialog.Feedback.Saved",
        "Dialog.Feedback.NoService",
        "Help.Topic.Start.Title",
        "Help.Topic.Start.Body",
        "Help.Topic.Languages.Title",
        "Help.Topic.Languages.Body",
        "Help.Topic.Connections.Title",
        "Help.Topic.Connections.Body",
        "Help.Topic.Results.Title",
        "Help.Topic.Results.Body",
        "Help.Topic.Debugging.Title",
        "Help.Topic.Debugging.Body",
        "Help.Topic.Ai.Title",
        "Help.Topic.Ai.Body",
        "Help.Topic.Cli.Title",
        "Help.Topic.Cli.Body",
        "Help.Topic.Privacy.Title",
        "Help.Topic.Privacy.Body",
        "Help.Topic.WhatsNew.Title",
        "Help.Topic.WhatsNew.Body",
    ];

    [Fact]
    public void LanguagesDefineTheSameKeys()
    {
        var english = Read("Strings.resx");
        var chinese = Read("Strings.zh-Hans.resx");

        Assert.Equal(
            english.Keys.OrderBy(key => key, StringComparer.Ordinal),
            chinese.Keys.OrderBy(key => key, StringComparer.Ordinal));

        Assert.All(english, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), pair.Key));
        Assert.All(chinese, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value), pair.Key));
    }

    [Fact]
    public void DialogAndSchemaKeysExistInBothLanguages()
    {
        var english = Read("Strings.resx");
        var chinese = Read("Strings.zh-Hans.resx");

        foreach (var key in RequiredKeys)
        {
            Assert.True(english.ContainsKey(key), $"英文缺少 {key}");
            Assert.True(chinese.ContainsKey(key), $"中文缺少 {key}");
        }
    }

    [Fact]
    public void ChineseCultureResolvesLocalizedText()
    {
        var localizer = Localizer.Create(new CultureInfo("zh-Hans"));

        Assert.Equal("保存", localizer["Dialog.Save"]);
    }

    [Fact]
    public void DebugSetNextStatementKeysSurviveIntoCompiledResource()
    {
        // .resx 里有键 ≠ 编译进 .resources：ResGen 曾经静默丢掉过 Dialog.OK（中英都丢）。
        // 菜单项绑的是 Localizer（读编译产物），所以这里必须走 Localizer 验一遍，
        // 否则界面上会直接显示出键名 Menu.Debug.SetNextStatement。
        var chinese = Localizer.Create(new CultureInfo("zh-Hans"));
        var english = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("设置下一语句", chinese["Menu.Debug.SetNextStatement"]);
        Assert.Equal("Set Next Statement", english["Menu.Debug.SetNextStatement"]);
        // 提示文案必须点出「需要引擎支持」的原因，否则灰掉的菜单项没法自解释。
        Assert.Contains("gotoTargets", chinese["Menu.Debug.SetNextStatement.Tip"], StringComparison.Ordinal);
    }

    [Fact]
    public void ScrollAndChartExportKeysSurviveIntoCompiledResource()
    {
        // 与上面那条同因：.resx 里有键 ≠ 编译进 .resources（ResGen 丢过 Dialog.OK）。
        // 菜单绑的是 Localizer，键丢了界面上直接显示 Menu.View.Scroll.LineUp 这种键名。
        var chinese = Localizer.Create(new CultureInfo("zh-Hans"));
        var english = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("滚动结果", chinese["Menu.View.ScrollResults"]);
        Assert.Equal("Scroll Results", english["Menu.View.ScrollResults"]);
        Assert.Equal("自动滚动结果到末尾", chinese["Menu.View.AutoScrollResults"]);
        Assert.Equal("导出图表 SVG…", chinese["Results.ExportChartSvg"]);

        // 10 条方向键 + 从编辑器 = 参考实现那一族的菜单项，少一条就是少一条命令。
        foreach (var suffix in new[]
                 {
                     "LineUp", "LineDown", "HalfPageUp", "HalfPageDown", "PageUp",
                     "PageDown", "Left", "Right", "ToStart", "ToEnd", "FromEditor",
                 })
        {
            var key = "Menu.View.Scroll." + suffix;
            var text = chinese[key];
            Assert.False(string.IsNullOrWhiteSpace(text), key);
            Assert.DoesNotContain("Menu.View.Scroll.", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ArcExportNoLocalPathKeySurvivesIntoCompiledResource()
    {
        // Arc 的图表/HTML 导出在远端位置会显示这条提示；键缺失时 Loc?[...] 会直接显示键名，
        // ?? 后面的中文兜底根本不会触发（missing key 返回的是 key 本身，不是 null）。
        var chinese = Localizer.Create(new CultureInfo("zh-Hans"));
        var english = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("该位置不支持直接写文件，请选择本地文件夹。", chinese["Results.Export.NoLocalPath"]);
        Assert.Contains("local folder", english["Results.Export.NoLocalPath"], StringComparison.Ordinal);
    }

    [Fact]
    public void NestingKeysSurviveIntoCompiledResource()
    {
        // 与滚动/导出那两条同因：.resx 里有键 ≠ 编译进 .resources。
        // 6 条菜单命令 + 子菜单标题 + 状态栏两条回执，缺哪一条界面上都会显示键名。
        var chinese = Localizer.Create(new CultureInfo("zh-Hans"));
        var english = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("折叠结果嵌套层级", chinese["Menu.View.NestingResults"]);
        Assert.Equal("Collapse Results To Nesting Levels", english["Menu.View.NestingResults"]);

        foreach (var suffix in new[] { "Level0", "Level1", "Level2", "Level3", "Level4", "ShowAll" })
        {
            var key = "Menu.View.Nesting." + suffix;
            var chineseText = chinese[key];
            Assert.False(string.IsNullOrWhiteSpace(chineseText), key);
            Assert.DoesNotContain("Menu.View.Nesting.", chineseText, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(english[key]), key);
        }

        // 状态栏回执要能带层级数字：占位符写错时界面会原样显示 "{0}"。
        Assert.Equal("结果已折叠到 2 层嵌套", chinese.Format("Results.Nesting.Applied", 2));
        Assert.Equal("已展开所有嵌套层级", chinese["Results.Nesting.All"]);
    }

    [Fact]
    public void MissingTranslationFallsBackToEnglishAndRaisesNotice()
    {
        var localizer = Localizer.Create(new CultureInfo("fr-FR"));
        var notices = new List<string>();
        localizer.FallbackUsed += (_, args) => notices.Add(args.Key);

        Assert.Equal("Save", localizer["Dialog.Save"]);

        Assert.Equal(["Dialog.Save"], notices);
    }

    [Fact]
    public void AuditRound14KeysSurviveIntoCompiledResource()
    {
        var chinese = Localizer.Create(new CultureInfo("zh-Hans"));
        var english = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("Image", english["Results.Image"]);
        Assert.Equal("图片", chinese["Results.Image"]);
        Assert.Equal("Run query / continue debugging", english["Help.Shortcut.Run"]);
        Assert.Equal("运行当前查询 / 调试会话中继续", chinese["Help.Shortcut.Run"]);
        Assert.Equal("Local variable", english["Completion.Kind.Local"]);
        Assert.Equal("局部变量", chinese["Completion.Kind.Local"]);
        Assert.Equal("Server name is required.", english["Dialog.AI.Mcp.Validation.NameRequired"]);
        Assert.Equal("Read: failed, manifest not found: {0}", english["Update.ReadMissing"]);
        Assert.Equal("Scripts folder is empty", english["Explorer.ScriptsEmpty"]);
        Assert.Contains("Image", english["Results.Image.Undecodable"], StringComparison.Ordinal);
    }

    [Fact]
    public void AuditRound15KeysSurviveIntoCompiledResource()
    {
        var chinese = Localizer.Create(new CultureInfo("zh-Hans"));
        var english = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal("[External code]", english["Debug.ExternalCode"]);
        Assert.Equal("[外部代码]", chinese["Debug.ExternalCode"]);
        Assert.Equal("(Expand to load…)", english["Debug.ExpandToLoad"]);
        Assert.Equal("Expand failed", english["Schema.ExpandFailed"]);
        Assert.Contains("not ready", english["Control.NotReady"], StringComparison.Ordinal);
        Assert.Contains("results directory", english["Results.WebView.SizeLimitDetail"], StringComparison.Ordinal);
        Assert.Equal("This host does not support script execution.", english["Ai.HostNoScriptRun"]);
        Assert.Equal("[Output too long, truncated]", english["Results.OutputTruncated"]);
        Assert.Equal("Syntax", english["Results.Tab.Syntax"]);
        Assert.Equal("语法", chinese["Results.Tab.Syntax"]);
    }

    [Fact]
    public void ContentFallbackUsesLocalizedFileWhenPresent()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-loc-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "zh-Hans"));
            File.WriteAllText(Path.Combine(root, "welcome.txt"), "Hello");
            File.WriteAllText(Path.Combine(root, "zh-Hans", "welcome.txt"), "你好");

            var fallback = new ContentFallback(new CultureInfo("zh-Hans"));
            Assert.Equal("你好", fallback.ReadAllText(root, "welcome.txt"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ContentFallbackReportsMissingLocalizedFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-loc-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "welcome.txt"), "Hello");

            var fallback = new ContentFallback(new CultureInfo("fr-FR"));
            var notices = new List<string>();
            fallback.FallbackUsed += (_, args) => notices.Add(args.Key);

            Assert.Equal("Hello", fallback.ReadAllText(root, "welcome.txt"));
            Assert.Equal(["welcome.txt"], notices);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static Dictionary<string, string> Read(string fileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, fileName);
        Assert.True(File.Exists(path), $"找不到资源文件：{path}");

        return XDocument.Load(path)
            .Root!
            .Elements("data")
            .Where(element => element.Attribute("name") is not null)
            .ToDictionary(
                element => element.Attribute("name")!.Value,
                element => element.Element("value")?.Value ?? string.Empty,
                StringComparer.Ordinal);
    }
}
