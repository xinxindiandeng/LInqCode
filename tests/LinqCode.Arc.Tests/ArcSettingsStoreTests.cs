using LinqCode.Arc.Services.Settings;
using Xunit;

namespace LinqCode.Arc.Tests;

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
    public void SessionSaveUpdatesCurrentImmediatelyButDefersDiskWrite()
    {
        var root = TempRoot();
        var path = Path.Combine(root, "arc", "settings.json");
        try
        {
            var session = new ArcPreferencesSession(new ArcSettingsStore(path), new ArcPreferences());

            session.Save(new ArcPreferences { Theme = "dark", FontSize = 18 });

            // 内存快照立即生效：界面读 Current 不卡顿。
            Assert.Equal("dark", session.Current.Theme);
            Assert.Equal(18, session.Current.FontSize);
            // 落盘在防抖窗口内尚未发生。
            Assert.False(File.Exists(path));
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void SessionFlushPersistsLatestSnapshot()
    {
        var root = TempRoot();
        var path = Path.Combine(root, "arc", "settings.json");
        try
        {
            var store = new ArcSettingsStore(path);
            var session = new ArcPreferencesSession(store, new ArcPreferences());
            session.Save(new ArcPreferences { Theme = "light" });
            session.Save(new ArcPreferences { Theme = "dark", FontSize = 22 });

            session.Flush();

            Assert.Equal(new ArcPreferences { Theme = "dark", FontSize = 22 }, store.Load());
        }
        finally
        {
            DeleteQuietly(root);
        }
    }

    [Fact]
    public void SessionDisposeFlushesPendingWrite()
    {
        var root = TempRoot();
        var path = Path.Combine(root, "arc", "settings.json");
        try
        {
            var store = new ArcSettingsStore(path);
            var session = new ArcPreferencesSession(store, new ArcPreferences());
            session.Save(new ArcPreferences { Theme = "dark", Culture = "en" });

            session.Dispose();

            Assert.Equal(new ArcPreferences { Theme = "dark", Culture = "en" }, store.Load());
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
