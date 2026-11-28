using LinqCode.Abstractions.Connections;
using LinqCode.Extensibility;
using Xunit;

namespace LinqCode.Extensibility.Tests;

public sealed class ExtensibilityContractTests
{
    [Fact]
    public void SampleDriverLifecycleUsesOnlyPublicContracts()
    {
        var driver = new SampleDriver();
        var info = new ConnectionInfo
        {
            Name = "demo",
            DriverId = "sample",
            ConnectionString = "Data Source=:memory:",
        };

        Assert.Equal("demo @ sample", driver.GetConnectionDescription(info));
        Assert.True(driver.TestConnection(info));
        Assert.False(driver.TestConnection(new ConnectionInfo { Name = "empty" }));
        Assert.True(driver.ShowConnectionDialog(info, ConnectionDialogOptions.NewConnection));
        Assert.Contains("Sample.Data", driver.GetNamespacesToAdd(info));
        Assert.Contains("Sample.Data.dll", driver.GetAssembliesToAdd(info));

        object? dumped = null;
        var manager = new QueryExecutionManager
        {
            ConnectionName = info.Name,
            Dump = (value, title) => dumped = title + "=" + value,
        };

        var context = driver.CreateContext(info, manager);
        Assert.NotNull(context);
        driver.InitializeContext(info, context, manager);
        manager.Write(42, "answer");
        driver.OnQueryFinishing(info, context, manager);
        driver.TearDownContext(info, context, manager);

        Assert.Equal(new[] { "dialog:True", "create", "initialize", "finishing", "teardown" }, driver.Lifecycle);
        Assert.Equal("answer=42", dumped);
    }

    [Fact]
    public void CustomMemberProviderDescribesExtraColumns()
    {
        var driver = new SampleDriver();
        var info = new ConnectionInfo { Name = "demo", DriverId = "sample" };
        var context = driver.CreateContext(info, new QueryExecutionManager());

        var provider = driver.GetCustomDisplayMemberProvider(context!);

        Assert.NotNull(provider);
        Assert.Equal(new[] { "Connection" }, provider.GetNames());
        Assert.Equal(new[] { typeof(string) }, provider.GetTypes());
        Assert.Equal(new[] { "demo" }, provider.GetValues());
        Assert.Null(driver.GetCustomDisplayMemberProvider(new object()));
    }

    [Fact]
    public void SamplePluginsAreDiscoverable()
    {
        var commands = new SampleCommands().GetCommands().ToArray();
        var command = Assert.Single(commands);
        Assert.Equal("sample.hello", command.Id);
        Assert.Equal("Plugin.Sample.Hello", command.TextKey);

        var renderer = new SampleRenderer();
        Assert.Equal("sample.renderer", renderer.Id);
        var node = new LinqCode.Core.Results.ObjectNode(LinqCode.Core.Results.ObjectNodeKind.Object, "Sample.Row");
        Assert.True(renderer.CanRender(node));
        Assert.Contains("Sample.Row", renderer.Render(node), StringComparison.Ordinal);
    }

    [Fact]
    public void PublicApiMatchesBaseline()
    {
        var actual = Normalize(PublicApi.Describe(typeof(DataContextDriver).Assembly));
        var baseline = Path.Combine(AppContext.BaseDirectory, "PublicApi", "extensibility.txt");
        var update = Environment.GetEnvironmentVariable("LINQCODE_UPDATE_PUBLIC_API");

        if (!string.IsNullOrWhiteSpace(update))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(update)!);
            File.WriteAllText(update, actual);
            return;
        }

        Assert.True(File.Exists(baseline), "缺少公开 API 基线文件：" + baseline);
        Assert.Equal(Normalize(File.ReadAllText(baseline)), actual);
    }

    [Fact]
    public void PublicApiHasNoUiFrameworkTypes()
    {
        var assembly = typeof(DataContextDriver).Assembly;

        var leaked = PublicApi.FindFrameworkTypes(assembly);

        Assert.Empty(leaked);
        Assert.False(PublicApi.ReferencesFramework(assembly));
    }

    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
}
