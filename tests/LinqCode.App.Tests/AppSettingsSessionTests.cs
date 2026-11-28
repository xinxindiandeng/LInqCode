using System.IO;
using LinqCode.App.Composition;
using LinqCode.Runtime.Settings;
using Xunit;

namespace LinqCode.App.Tests;

/// <summary>
/// settings.json 的往返：设置弹窗改的每一项都必须真的落盘，重启后还能读回来。
/// </summary>
public sealed class AppSettingsSessionTests
{
    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), $"lp-settings-{Guid.NewGuid():N}.json");

    [Fact]
    public void SavePreferencesPersistsEveryFieldTheDialogEdits()
    {
        var path = TempPath();
        try
        {
            var store = new SettingsStore(path);
            var session = new AppSettingsSession(store, new AppSettings(), "system");

            var preferences = session.CreatePreferences() with
            {
                Culture = "en",
                Theme = "dark",
                FontSize = 16,
                WordWrap = true,
                ShowLineNumbers = false,
                TabSize = 2,
                UseSpaces = false,
                HotReload = true,
                ShowResultsPanel = false,
                MaxRows = 5000,
                MaxDepth = 32,
                MaxStringLength = 500_000,
                ProcessIsolation = false,
                SoftCancelMs = 1500,
                HardCancelMs = 9000,
            };

            session.SavePreferences(preferences);

            // 从磁盘重新读一遍：只断言内存快照的话，字段名写错（比如落到 Extra 里）也看不出来。
            var reloaded = store.Load();

            Assert.Equal("en", reloaded.Ui.Culture);
            Assert.Equal("dark", reloaded.Ui.Theme);
            Assert.Equal(16, reloaded.Ui.FontSize);
            Assert.False(reloaded.Ui.ShowResultsPanel);
            Assert.True(reloaded.Editor.WordWrap);
            Assert.False(reloaded.Editor.ShowLineNumbers);
            Assert.Equal(2, reloaded.Editor.TabSize);
            Assert.False(reloaded.Editor.UseSpaces);
            Assert.True(reloaded.Editor.HotReload);
            Assert.Equal(5000, reloaded.Results.MaxRows);
            Assert.Equal(32, reloaded.Results.MaxDepth);
            Assert.Equal(500_000, reloaded.Results.MaxStringLength);
            Assert.Equal("inproc", reloaded.Execution.Isolation);
            Assert.False(reloaded.Execution.ProcessIsolation);
            Assert.Equal(1500, reloaded.Execution.SoftCancelMs);
            Assert.Equal(9000, reloaded.Execution.HardCancelMs);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SavingPreferencesKeepsSectionsTheDialogNeverTouches()
    {
        var path = TempPath();
        try
        {
            var original = new AppSettings
            {
                Files = new FilesSettings { AutoSaveSeconds = 7, RecentLimit = 3 },
                Ai = new AiSettings { Enabled = true, Model = "demo-model" },
                Ui = new UiSettings { RestoreLayout = false },
            };
            var store = new SettingsStore(path);
            var session = new AppSettingsSession(store, original, "system");

            session.SavePreferences(session.CreatePreferences() with { FontSize = 15 });

            var reloaded = store.Load();
            Assert.Equal(7, reloaded.Files.AutoSaveSeconds);
            Assert.Equal(3, reloaded.Files.RecentLimit);
            Assert.True(reloaded.Ai.Enabled);
            Assert.Equal("demo-model", reloaded.Ai.Model);
            Assert.False(reloaded.Ui.RestoreLayout);
            Assert.Equal(15, reloaded.Ui.FontSize);
            Assert.Equal(4, reloaded.Editor.TabSize);
            Assert.True(reloaded.Editor.UseSpaces);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CreatePreferencesReflectsWhatWasLoadedFromDisk()
    {
        var path = TempPath();
        try
        {
            var store = new SettingsStore(path);
            var onDisk = new AppSettings
            {
                Ui = new UiSettings { Culture = "en", Theme = "dark", FontSize = 18, ShowResultsPanel = false },
                Editor = new EditorSettings
                {
                    WordWrap = true,
                    ShowLineNumbers = false,
                    TabSize = 2,
                    UseSpaces = false,
                    HotReload = true,
                },
                Results = new ResultsSettings { MaxRows = 250, MaxDepth = 12, MaxStringLength = 2000 },
                Execution = new ExecutionSettings { Isolation = "inproc", SoftCancelMs = 800, HardCancelMs = 1600 },
            };
            store.Save(onDisk);

            var session = new AppSettingsSession(store, store.Load(), "dark");
            var preferences = session.CreatePreferences();

            Assert.Equal("en", preferences.Culture);
            Assert.Equal("dark", preferences.Theme);
            Assert.Equal(18, preferences.FontSize);
            Assert.False(preferences.ShowResultsPanel);
            Assert.True(preferences.WordWrap);
            Assert.False(preferences.ShowLineNumbers);
            Assert.Equal(2, preferences.TabSize);
            Assert.False(preferences.UseSpaces);
            Assert.True(preferences.HotReload);
            Assert.Equal(250, preferences.MaxRows);
            Assert.Equal(12, preferences.MaxDepth);
            Assert.Equal(2000, preferences.MaxStringLength);
            Assert.False(preferences.ProcessIsolation);
            Assert.Equal(800, preferences.SoftCancelMs);
            Assert.Equal(1600, preferences.HardCancelMs);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
