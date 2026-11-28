using LinqCode.Abstractions.Connections;
using LinqCode.Core.Results;
using LinqCode.Extensibility;

namespace LinqCode.Extensibility.Tests;

/// <summary>AC-EXT-01：以第三方方式实现的驱动，只依赖 Extensibility 契约。</summary>
internal sealed class SampleDriver : DataContextDriver
{
    public List<string> Lifecycle { get; } = [];

    public override string Name => "Sample";

    public override string Author => "LinqCode.Tests";

    public override string GetConnectionDescription(IConnectionInfo cxInfo) =>
        $"{cxInfo.Name} @ {cxInfo.DriverId}";

    public override bool ShowConnectionDialog(IConnectionInfo cxInfo, ConnectionDialogOptions options)
    {
        Lifecycle.Add("dialog:" + options.IsNew);
        return options.IsNew;
    }

    public override bool TestConnection(IConnectionInfo cxInfo) => !string.IsNullOrEmpty(cxInfo.ConnectionString);

    public override IEnumerable<string> GetAssembliesToAdd(IConnectionInfo cxInfo) => ["Sample.Data.dll"];

    public override IEnumerable<string> GetNamespacesToAdd(IConnectionInfo cxInfo) => ["Sample.Data"];

    public override object? CreateContext(IConnectionInfo cxInfo, QueryExecutionManager mgr)
    {
        Lifecycle.Add("create");
        return new SampleContext(cxInfo.Name);
    }

    public override void InitializeContext(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr) =>
        Lifecycle.Add("initialize");

    public override void OnQueryFinishing(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr) =>
        Lifecycle.Add("finishing");

    public override void TearDownContext(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr) =>
        Lifecycle.Add("teardown");

    public override ICustomMemberProvider? GetCustomDisplayMemberProvider(object obj) =>
        obj is SampleContext context ? new SampleMembers(context) : null;

    private sealed record SampleContext(string Name);

    private sealed class SampleMembers(SampleContext context) : ICustomMemberProvider
    {
        public IEnumerable<string> GetNames() => ["Connection"];

        public IEnumerable<Type> GetTypes() => [typeof(string)];

        public IEnumerable<object?> GetValues() => [context.Name];
    }
}

/// <summary>AC-EXT-01：语言插件同样只依赖契约的编译入口。</summary>
internal sealed class SampleLanguage : ILanguageProvider
{
    public string Id => "sample.lang";

    public string DisplayNameKey => "Language.Sample";

    public IReadOnlyList<string> FileExtensions => [".smp"];

    public ILexer CreateLexer() => new SampleLexer();

    public LanguageCompileOptions GetCompileOptions() => new("C#", ["System"]);

    private sealed class SampleLexer : ILexer
    {
        public IReadOnlyList<LexToken> Tokenize(string text) =>
            text.Length == 0 ? [] : [new LexToken(0, text.Length, "Text")];
    }
}

internal sealed class SampleCommands : ICommandProvider
{
    public IEnumerable<PluginCommand> GetCommands() =>
    [
        new("sample.hello", "Plugin.Sample.Hello", null, (_, _) => Task.CompletedTask),
    ];
}

internal sealed class SampleRenderer : IResultRenderer
{
    public string Id => "sample.renderer";

    public bool CanRender(ObjectNode node) => node.TypeName == "Sample.Row";

    public string Render(ObjectNode node) => "<div>" + node.TypeName + "</div>";
}
