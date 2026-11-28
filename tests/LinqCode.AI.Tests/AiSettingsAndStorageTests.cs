using System.Net;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.AI.Memory;
using LinqCode.AI.Safety;
using LinqCode.AI.Settings;
using LinqCode.AI.Skills;
using Xunit;

namespace LinqCode.AI.Tests;

public sealed class AiSettingsAndStorageTests
{
    [Fact]
    public async Task SettingsRoundTripKeepsKeyOutOfJson()
    {
        using var directory = new TempDirectory();
        var options = new AiModuleOptions { DataRoot = directory.Path };
        var secrets = new FakeSecretStore();
        var service = new AiSettingsService(
            options,
            new EndpointValidator((_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") })),
            secrets);
        var profile = new AiProfile(
            "work",
            "Work",
            "https://api.example.com/v1",
            "gpt-test",
            "ai.work",
            0.4f,
            1024,
            30);
        await service.SaveAsync(new AiSettingsSnapshot("work", [profile]), CancellationToken.None);
        await service.SetApiKeyAsync("work", "super-secret", CancellationToken.None);

        var json = await File.ReadAllTextAsync(Path.Combine(directory.Path, "settings.json"));
        Assert.DoesNotContain("super-secret", json, StringComparison.Ordinal);
        Assert.Contains("ai.work", json, StringComparison.Ordinal);

        var reloaded = new AiSettingsService(options, new EndpointValidator(), secrets);
        Assert.Equal("gpt-test", reloaded.Current.ActiveProfile?.Model);
        Assert.True(await reloaded.HasApiKeyAsync("work", CancellationToken.None));
    }

    [Fact]
    public async Task SkillCatalogLoadsBuiltinsAndUserSkills()
    {
        using var directory = new TempDirectory();
        var options = new AiModuleOptions { DataRoot = directory.Path };
        var catalog = new FileAiSkillCatalog(options);

        var builtins = await catalog.ListAsync(CancellationToken.None);
        var sql = Assert.Single(builtins, item => item.Id == "sql-analysis");
        Assert.True(sql.BuiltIn);
        Assert.True(sql.Enabled);
        Assert.Contains("schema", await catalog.LoadPromptAsync("sql-analysis", CancellationToken.None),
            StringComparison.OrdinalIgnoreCase);

        var skillDirectory = Path.Combine(catalog.RootDirectory, "my-skill");
        Directory.CreateDirectory(skillDirectory);
        await File.WriteAllTextAsync(
            Path.Combine(skillDirectory, "skill.json"),
            """{"name":"Mine","description":"custom","triggers":["/mine"]}""");
        await File.WriteAllTextAsync(Path.Combine(skillDirectory, "SKILL.md"), "my prompt");

        var withUser = await catalog.ListAsync(CancellationToken.None);
        var mine = Assert.Single(withUser, item => item.Id == "my-skill");
        // 缺省启用：新放进来的技能无需先手动开启即生效（与内置技能一致）。
        Assert.True(mine.Enabled);
        Assert.Equal("my prompt", await catalog.LoadPromptAsync("my-skill", CancellationToken.None));

        await catalog.SetEnabledAsync("my-skill", true, CancellationToken.None);
        var enabled = Assert.Single(
            await catalog.ListAsync(CancellationToken.None),
            item => item.Id == "my-skill");
        Assert.True(enabled.Enabled);
        Assert.Null(await catalog.LoadPromptAsync("../escape", CancellationToken.None));
    }

    [Fact]
    public async Task MemoryStoreBacksUpAndProtectsActiveFile()
    {
        using var directory = new TempDirectory();
        using var store = new FileAiMemoryStore(new AiModuleOptions { DataRoot = directory.Path });

        await store.WriteAsync("notes", "one", append: false, CancellationToken.None);
        await store.WriteAsync("notes", "two", append: true, CancellationToken.None);
        var content = await store.ReadAsync("notes", CancellationToken.None);
        Assert.Contains("one", content, StringComparison.Ordinal);
        Assert.Contains("two", content, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(store.RootDirectory, "notes.md.bak")));

        await store.SetActiveAsync("notes", CancellationToken.None);
        Assert.Equal(content, await store.ReadActiveAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.DeleteAsync("notes", CancellationToken.None));

        await store.SetActiveAsync("main", CancellationToken.None);
        await store.DeleteAsync("notes", CancellationToken.None);
        Assert.Null(await store.ReadAsync("notes", CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(
            () => store.WriteAsync("../escape", "x", append: false, CancellationToken.None));
    }

    private sealed class FakeSecretStore : ISecretStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public bool IsAvailable => true;

        public Task SetAsync(string key, string secret, CancellationToken cancellationToken = default)
        {
            _values[key] = secret;
            return Task.CompletedTask;
        }

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(_values.GetValueOrDefault(key));

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
        {
            _values.Remove(key);
            return Task.CompletedTask;
        }
    }
}