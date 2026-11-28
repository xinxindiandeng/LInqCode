using System.Text.Json;
using LinqCode.Runtime.Settings;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-settings-" + Guid.NewGuid().ToString("N"));

    private string PathOf(string name = "settings.json") => Path.Combine(_dir, name);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void LoadMissingFileReturnsDefaults()
    {
        var store = new SettingsStore(PathOf());
        var settings = store.Load();

        Assert.Equal(SettingsSchema.CurrentVersion, settings.Version);
        Assert.Equal("zh-Hans", settings.Ui.Culture);
        Assert.True(settings.Execution.ProcessIsolation);
        Assert.Empty(store.LastWarnings);
    }

    [Fact]
    public void SaveRoundTripsAndLeavesNoTempFiles()
    {
        var store = new SettingsStore(PathOf());
        store.Save(new AppSettings { Ui = new UiSettings { Culture = "en", FontSize = 15 } });

        Assert.True(File.Exists(PathOf()));
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp-*"));

        var loaded = new SettingsStore(PathOf()).Load();
        Assert.Equal("en", loaded.Ui.Culture);
        Assert.Equal(15, loaded.Ui.FontSize);
    }

    [Fact]
    public void LoadCorruptJsonBacksUpAndReturnsDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathOf(), "{ not valid json");

        var store = new SettingsStore(PathOf());
        var settings = store.Load();

        Assert.Equal(SettingsSchema.CurrentVersion, settings.Version);
        Assert.NotEmpty(Directory.GetFiles(_dir, "*.bad-*-corrupt"));
        Assert.False(File.Exists(PathOf()));
    }

    [Fact]
    public void LoadFutureVersionBacksUpAndReturnsDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathOf(), JsonSerializer.Serialize(new AppSettings { Version = SettingsSchema.CurrentVersion + 1 }));

        var store = new SettingsStore(PathOf());
        var settings = store.Load();

        Assert.Equal(SettingsSchema.CurrentVersion, settings.Version);
        Assert.NotEmpty(Directory.GetFiles(_dir, "*.bad-*-version"));
        Assert.NotEmpty(store.LastWarnings);
    }

    [Fact]
    public void LoadOlderVersionMigratesToCurrent()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(PathOf(), JsonSerializer.Serialize(new { version = 0, ui = new { culture = "en" } }));

        var settings = new SettingsStore(PathOf()).Load();

        Assert.Equal(SettingsSchema.CurrentVersion, settings.Version);
        Assert.Equal("en", settings.Ui.Culture);
    }

    [Fact]
    public void SavePlaintextSecretsAreRedacted()
    {
        var store = new SettingsStore(PathOf());
        store.Save(new AppSettings
        {
            Ai = new AiSettings
            {
                KeyRef = "sk-live-abcdefghijklmnopqrstuvwxyz",
                Endpoint = "https://api.example.com?api_key=sk-live-abcdefghijklmnopqrstuvwxyz",
                Model = "gpt-4o",
            },
        });

        var json = File.ReadAllText(PathOf());
        Assert.DoesNotContain("sk-live-abcdefghijklmnopqrstuvwxyz", json);
        Assert.NotEmpty(store.LastWarnings);

        var loaded = new SettingsStore(PathOf()).Load();
        Assert.Equal(string.Empty, loaded.Ai.KeyRef);
        Assert.Equal("gpt-4o", loaded.Ai.Model);
    }

    [Fact]
    public void SaveSecretReferenceIsPreserved()
    {
        var store = new SettingsStore(PathOf());
        store.Save(new AppSettings { Ai = new AiSettings { KeyRef = "secret://ai/openai" } });

        var loaded = new SettingsStore(PathOf()).Load();
        Assert.Equal("secret://ai/openai", loaded.Ai.KeyRef);
        Assert.Empty(store.LastWarnings);
    }

    [Fact]
    public void SaveConcurrentWritersAlwaysProduceValidJson()
    {
        var store = new SettingsStore(PathOf());
        Parallel.For(0, 20, i =>
            store.Save(new AppSettings { Ui = new UiSettings { FontSize = 10 + (i % 10) } }));

        var json = File.ReadAllText(PathOf());
        var parsed = JsonSerializer.Deserialize<AppSettings>(json);
        Assert.NotNull(parsed);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp-*"));
    }

    [Fact]
    public void MigrateFromZeroAlignsVersion()
    {
        var migrated = SettingsStore.Migrate(0);
        Assert.Equal(SettingsSchema.CurrentVersion, migrated.Version);
    }
}
