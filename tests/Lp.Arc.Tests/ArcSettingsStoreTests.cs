using Lp.Arc.Services.Settings;
using Xunit;

namespace Lp.Arc.Tests;

/// <summary>Arc 设置文件：读写往返、损坏回退、坏值收敛。</summary>
public sealed class ArcSettingsStoreTests
{
    [Fact]
    public void MissingFileYieldsDefaults()
    {
        var root = TempRoot();
        try
        {
            var store = new ArcSettingsStore(Path.Combine(root, "arc", "settings.json"));

            var preferences = store.Load();

            Assert.Equal("zh-Hans", preferences.Culture);
            Assert.Equal("system", preferences.Theme);
            Assert.True(preferences.ShowExplorer);
            Assert.True(preferences.ShowResultsPanel);
            Assert.Equal(2000, preferences.SoftCancelMs);
            Assert.Equal(5000, preferences.HardCancelMs);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void SaveThenLoadRoundTripsEveryField()
    {
        var root = TempRoot();
        try
        {
            var store = new ArcSettingsStore(Path.Combine(root, "arc", "settings.json"));
            var saved = new ArcPreferences
            {
                Culture = "en",
                Theme = "dark",
                FontSize = 15,
                WordWrap = true,
                HotReload = true,
                ShowExplorer = false,
                ShowResultsPanel = false,
                ProcessIsolation = true,
                SoftCancelMs = 1500,
                HardCancelMs = 3000,
            };

            store.Save(saved);
            var loaded = store.Load();

            Assert.Equal(saved, loaded);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void CorruptJsonFallsBackToDefaultsWithoutThrowing()
    {
        var root = TempRoot();
        try
        {
            var path = Path.Combine(root, "arc", "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ not json");

            var preferences = new ArcSettingsStore(path).Load();

            Assert.Equal(new ArcPreferences(), preferences);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void SaveLeavesNoTemporaryFileBehind()
    {
        var root = TempRoot();
        try
        {
            var directory = Path.Combine(root, "arc");
            var store = new ArcSettingsStore(Path.Combine(directory, "settings.json"));

            store.Save(new ArcPreferences { Theme = "light" });

            var only = Assert.Single(Directory.GetFiles(directory));
            Assert.EndsWith("settings.json", only, StringComparison.Ordinal);
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void NormalizeClampsTimeoutAndTheme()
    {
        var preferences = new ArcPreferences
        {
            Culture = "  en  ",
            Theme = "DARK",
            FontSize = 100,
            SoftCancelMs = 4000,
            HardCancelMs = 1000,
        }.Normalize();

        Assert.Equal("en", preferences.Culture);
        Assert.Equal("dark", preferences.Theme);
        Assert.Equal(32, preferences.FontSize);
        Assert.Equal(4000, preferences.SoftCancelMs);
        Assert.Equal(5000, preferences.HardCancelMs);
    }

    [Fact]
    public void NonPositiveTimeoutsReturnToDefaults()
    {
        var preferences = new ArcPreferences
        {
            Theme = "neon",
            SoftCancelMs = 0,
            HardCancelMs = -1,
        }.Normalize();

        Assert.Equal("system", preferences.Theme);
        Assert.Equal(2000, preferences.SoftCancelMs);
        Assert.Equal(5000, preferences.HardCancelMs);
    }

    private static string TempRoot() =>
        Path.Combine(Path.GetTempPath(), "lp-arc-settings-" + Guid.NewGuid().ToString("N"));

    private static void DeleteQuietly(string root)
    {
        try
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}
