using System.Globalization;
using System.IO;
using System.Xml.Linq;
using Lp.Localization;
using Xunit;

namespace Lp.UI.Tests;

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
        "Schema.AddConnection",
        "Schema.EditConnection",
        "Schema.DeleteConnection",
        "Schema.ConfirmDelete",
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
    public void MissingTranslationFallsBackToEnglishAndRaisesNotice()
    {
        var localizer = Localizer.Create(new CultureInfo("fr-FR"));
        var notices = new List<string>();
        localizer.FallbackUsed += (_, args) => notices.Add(args.Key);

        Assert.Equal("Save", localizer["Dialog.Save"]);

        Assert.Equal(["Dialog.Save"], notices);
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
