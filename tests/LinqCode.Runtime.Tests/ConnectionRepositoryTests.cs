using System.Text.Json;
using LinqCode.Abstractions.Connections;
using LinqCode.Runtime.Connections;
using Xunit;

namespace LinqCode.Runtime.Tests;

public sealed class ConnectionRepositoryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-conn-" + Guid.NewGuid().ToString("N"));

    public ConnectionRepositoryTests() => Directory.CreateDirectory(_dir);

    private string ConnectionsPath => Path.Combine(_dir, "connections.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public async Task SaveExtractsPasswordIntoSecretStore()
    {
        var secrets = new FakeSecretStore();
        var repository = new ConnectionRepository(ConnectionsPath, secrets);
        var connection = new ConnectionInfo
        {
            Name = "Demo",
            DriverId = "lp.efcore.sqlite",
            ConnectionString = "Data Source=demo.db;User ID=u;Password=hunter2;Encrypt=false",
        };

        await repository.SaveAsync(connection);

        var raw = File.ReadAllText(ConnectionsPath);
        Assert.DoesNotContain("hunter2", raw, StringComparison.Ordinal);
        Assert.Contains("\"passwordRef\": \"secret://conn/", raw, StringComparison.Ordinal);
        Assert.Equal("hunter2", secrets.Values["conn/" + connection.Id.ToString("D")]);
        Assert.DoesNotContain("Password", connection.ConnectionString, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Data Source=demo.db", connection.ConnectionString, StringComparison.Ordinal);
        Assert.NotNull(connection.PasswordRef);
    }

    [Fact]
    public async Task SaveRejectsPlaintextWhenSecretStoreUnavailable()
    {
        var repository = new ConnectionRepository(ConnectionsPath, new FakeSecretStore { IsAvailable = false });
        var connection = new ConnectionInfo
        {
            Name = "Demo",
            DriverId = "lp.efcore.sqlite",
            ConnectionString = "Data Source=demo.db;Password=hunter2",
        };

        await Assert.ThrowsAsync<SecretStoreUnavailableException>(() => repository.SaveAsync(connection));
        Assert.False(File.Exists(ConnectionsPath));
    }

    [Fact]
    public async Task DeleteRemovesSecretAndEntry()
    {
        var secrets = new FakeSecretStore();
        var repository = new ConnectionRepository(ConnectionsPath, secrets);
        var connection = new ConnectionInfo
        {
            Name = "Demo",
            DriverId = "lp.efcore.sqlite",
            ConnectionString = "Data Source=demo.db;Password=hunter2",
        };

        await repository.SaveAsync(connection);
        Assert.Single(repository.Connections);

        await repository.DeleteAsync(connection.Id);

        Assert.Empty(repository.Connections);
        Assert.Empty(secrets.Values);
        Assert.DoesNotContain("Demo", File.ReadAllText(ConnectionsPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportIsRedactedByDefault()
    {
        var repository = new ConnectionRepository(ConnectionsPath, new FakeSecretStore());
        var connection = new ConnectionInfo
        {
            Name = "Demo",
            DriverId = "lp.efcore.sqlite",
            ConnectionString = "Data Source=demo.db;Password=hunter2",
        };

        await repository.SaveAsync(connection);

        var redacted = repository.Export();
        Assert.DoesNotContain("hunter2", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("passwordRef", redacted, StringComparison.OrdinalIgnoreCase);

        var withReferences = repository.Export(includeSecretReferences: true);
        Assert.Contains("secret://conn/", withReferences, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", withReferences, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportImportRoundTripNeverContainsPlaintext()
    {
        var source = new ConnectionRepository(Path.Combine(_dir, "a.json"), new FakeSecretStore());
        var connection = new ConnectionInfo
        {
            Name = "Demo",
            DriverId = "lp.efcore.sqlite",
            ConnectionString = "Data Source=demo.db;Password=hunter2",
        };
        await source.SaveAsync(connection);

        var exported = source.Export();

        var target = new ConnectionRepository(Path.Combine(_dir, "b.json"), new FakeSecretStore());
        await target.ImportAsync(exported);

        var imported = Assert.Single(target.Connections);
        Assert.Equal("Demo", imported.Name);
        Assert.Null(imported.PasswordRef);
        Assert.DoesNotContain("hunter2", File.ReadAllText(Path.Combine(_dir, "b.json")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadMigratesPlaintextIntoSecretStore()
    {
        var id = Guid.NewGuid();
        await File.WriteAllTextAsync(ConnectionsPath, JsonSerializer.Serialize(new
        {
            version = 1,
            connections = new[]
            {
                new
                {
                    id,
                    name = "Legacy",
                    driverId = "lp.efcore.sqlite",
                    connectionString = "Data Source=legacy.db;Password=hunter2",
                    passwordRef = "plain-text-ref",
                    driverData = new Dictionary<string, string> { ["mapDates"] = "true" },
                    tags = new[] { "demo" },
                },
            },
        }));

        var secrets = new FakeSecretStore();
        var repository = new ConnectionRepository(ConnectionsPath, secrets);
        await repository.LoadAsync();

        var loaded = Assert.Single(repository.Connections);
        Assert.Equal("secret://conn/" + id.ToString("D"), loaded.PasswordRef);
        Assert.Equal("hunter2", secrets.Values["conn/" + id.ToString("D")]);
        Assert.DoesNotContain("hunter2", loaded.ConnectionString, StringComparison.Ordinal);
        Assert.Equal("true", loaded.DriverData["mapDates"]);
        Assert.Contains("demo", loaded.Tags);
        Assert.DoesNotContain("hunter2", File.ReadAllText(ConnectionsPath), StringComparison.Ordinal);
        Assert.DoesNotContain("plain-text-ref", File.ReadAllText(ConnectionsPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadWithoutSecretStoreDropsPlaintextAndWarns()
    {
        await File.WriteAllTextAsync(ConnectionsPath, JsonSerializer.Serialize(new
        {
            version = 1,
            connections = new[]
            {
                new
                {
                    id = Guid.NewGuid(),
                    name = "Legacy",
                    driverId = "lp.efcore.sqlite",
                    connectionString = "Data Source=legacy.db;Pwd=hunter2",
                },
            },
        }));

        var repository = new ConnectionRepository(
            ConnectionsPath,
            new FakeSecretStore { IsAvailable = false });
        await repository.LoadAsync();

        var loaded = Assert.Single(repository.Connections);
        Assert.DoesNotContain("hunter2", loaded.ConnectionString, StringComparison.Ordinal);
        Assert.NotEmpty(repository.LastWarnings);
        Assert.DoesNotContain("hunter2", File.ReadAllText(ConnectionsPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadCorruptFileBacksUpAndStartsEmpty()
    {
        await File.WriteAllTextAsync(ConnectionsPath, "{ not json");

        var repository = new ConnectionRepository(ConnectionsPath, new FakeSecretStore());
        await repository.LoadAsync();

        Assert.Empty(repository.Connections);
        Assert.NotEmpty(Directory.GetFiles(_dir, "*.bad-*-corrupt"));
    }

    [Fact]
    public void ConnectionStringSecretsHandlesQuotedSemicolons()
    {
        var found = ConnectionStringSecrets.TryExtract(
            "Provider=x;Password=\"p;a;ss\";Other=1;",
            out var sanitized,
            out var password);

        Assert.True(found);
        Assert.Equal("p;a;ss", password);
        Assert.Equal("Provider=x;Other=1", sanitized);
    }

    [Fact]
    public async Task FindByNameIsCaseInsensitive()
    {
        var repository = new ConnectionRepository(ConnectionsPath, new FakeSecretStore());
        await repository.SaveAsync(new ConnectionInfo { Name = "Demo", DriverId = "lp.efcore.sqlite" });

        Assert.NotNull(repository.FindByName("DEMO"));
        Assert.Null(repository.FindByName("missing"));
    }

    private sealed class FakeSecretStore : ISecretStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public bool IsAvailable { get; init; } = true;

        public IReadOnlyDictionary<string, string> Values => _values;

        public Task SetAsync(string key, string secret, CancellationToken cancellationToken = default)
        {
            _values[key] = secret;
            return Task.CompletedTask;
        }

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);

        public Task DeleteAsync(string key, CancellationToken cancellationToken = default)
        {
            _values.Remove(key);
            return Task.CompletedTask;
        }
    }
}
