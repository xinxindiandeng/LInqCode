using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Schema;
using LinqCode.UI.Schema;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class SchemaLoaderTests
{
    [Fact]
    public async Task RootsAndChildrenAreCached()
    {
        var provider = new FakeProvider();
        var loader = new SchemaLoader(driverId => driverId == "fake" ? provider : null);
        var connection = Connection();

        var first = await loader.LoadRootAsync(connection, CancellationToken.None);
        var second = await loader.LoadRootAsync(connection, CancellationToken.None);

        Assert.Same(first, second);
        Assert.Equal(1, provider.RootCalls);

        var root = Assert.Single(first);
        var children = await loader.LoadChildrenAsync(connection, root, CancellationToken.None);
        var cached = await loader.LoadChildrenAsync(connection, root, CancellationToken.None);

        Assert.Same(children, cached);
        Assert.Equal(1, provider.ChildrenCalls);
        Assert.Equal("People", Assert.Single(children).Name);
    }

    [Fact]
    public async Task InvalidateClearsOnlyRequestedConnection()
    {
        var provider = new FakeProvider();
        var loader = new SchemaLoader(_ => provider);
        var first = Connection(name: "First");
        var second = Connection(name: "Second");

        await loader.LoadRootAsync(first, CancellationToken.None);
        await loader.LoadRootAsync(second, CancellationToken.None);
        loader.Invalidate(first.Id);
        await loader.LoadRootAsync(first, CancellationToken.None);
        await loader.LoadRootAsync(second, CancellationToken.None);

        Assert.Equal(3, provider.RootCalls);
    }

    [Fact]
    public async Task MissingProviderFailsWithActionableMessage()
    {
        var loader = new SchemaLoader(_ => null);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => loader.LoadRootAsync(Connection("missing"), CancellationToken.None));

        Assert.Contains("missing", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FilterMatchesNameAndDetail()
    {
        SchemaNode[] nodes =
        [
            new("People", SchemaNodeKind.Table, Detail: "dbo"),
            new("Orders", SchemaNodeKind.Table),
        ];

        Assert.Equal("People", Assert.Single(SchemaLoader.Filter(nodes, "peo")).Name);
        Assert.Equal("People", Assert.Single(SchemaLoader.Filter(nodes, "dBo")).Name);
        Assert.Empty(SchemaLoader.Filter(nodes, "missing"));
        Assert.Equal(2, SchemaLoader.Filter(nodes, " ").Count);
    }

    [Fact]
    public void HasProviderReflectsLookup()
    {
        var loader = new SchemaLoader(driverId => driverId == "fake" ? new FakeProvider() : null);

        Assert.True(loader.HasProvider("fake"));
        Assert.False(loader.HasProvider("other"));
    }

    private static ConnectionInfo Connection(string driverId = "fake", string name = "Demo") =>
        new() { Name = name, DriverId = driverId };

    private sealed class FakeProvider : ISchemaProvider
    {
        public int RootCalls { get; private set; }

        public int ChildrenCalls { get; private set; }

        public string DriverId => "fake";

        public bool CanHandle(IConnectionInfo connection) => connection.DriverId == "fake";

        public Task<IReadOnlyList<SchemaNode>> GetRootAsync(
            IConnectionInfo connection,
            CancellationToken cancellationToken = default)
        {
            RootCalls++;
            IReadOnlyList<SchemaNode> nodes = [new SchemaNode("Demo", SchemaNodeKind.Connection, Tag: "root")];
            return Task.FromResult(nodes);
        }

        public Task<IReadOnlyList<SchemaNode>> GetChildrenAsync(
            IConnectionInfo connection,
            SchemaNode node,
            CancellationToken cancellationToken = default)
        {
            ChildrenCalls++;
            IReadOnlyList<SchemaNode> nodes = [new SchemaNode("People", SchemaNodeKind.Table, Detail: "dbo")];
            return Task.FromResult(nodes);
        }
    }
}
