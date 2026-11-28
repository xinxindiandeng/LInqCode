using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;

namespace TestPlugins;

/// <summary>正常命令插件：注册命令并在初始化时写设置。</summary>
public sealed class GoodPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.good",
        "Good Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.Commands);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        context.Logger.Info("good plugin initialized");
        context.Settings.SetValue("initialized", "true");
        context.Settings.Save();
        context.RegisterCommandProvider(new GoodCommands());
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }

    private sealed class GoodCommands : ICommandProvider
    {
        public IEnumerable<PluginCommand> GetCommands()
        {
            yield return new PluginCommand(
                "test.good.insert",
                "Plugin.Test.Insert",
                null,
                (context, cancellationToken) =>
                    context.ReplaceScriptTextAsync("// inserted by plugin", cancellationToken));
        }
    }
}

/// <summary>命令执行总是失败，用于验证熔断。</summary>
public sealed class FailingCommandPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.failing-command",
        "Failing Command",
        "1.0.0",
        "1.0",
        PluginCapabilities.Commands);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        context.RegisterCommandProvider(new FailingCommands());
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    private sealed class FailingCommands : ICommandProvider
    {
        public IEnumerable<PluginCommand> GetCommands()
        {
            yield return new PluginCommand(
                "test.failing.run",
                "Plugin.Test.Fail",
                null,
                (_, _) => throw new InvalidOperationException("命令执行失败"));
        }
    }
}

/// <summary>初始化抛异常，用于验证 PLG011。</summary>
public sealed class ThrowingPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.throwing",
        "Throwing Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.Commands);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("初始化故意失败");

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}

/// <summary>初始化不返回，用于验证 10 秒超时。</summary>
public sealed class SlowPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.slow",
        "Slow Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.Commands);

    public async ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken) =>
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}

/// <summary>未声明 Commands 能力却注册命令，用于验证 PLG008。</summary>
public sealed class UnauthorizedPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.unauthorized",
        "Unauthorized Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.ResultRenderer);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        context.RegisterCommandProvider(new EmptyCommands());
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    private sealed class EmptyCommands : ICommandProvider
    {
        public IEnumerable<PluginCommand> GetCommands() => [];
    }
}

/// <summary>元数据与清单不一致，用于验证 PLG008。</summary>
public sealed class MismatchedPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.other-id",
        "Mismatched Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.Commands);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}

/// <summary>需要 network 权限；权限缺失时加载器应在初始化前阻断。</summary>
public sealed class PermissionPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.permission",
        "Permission Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.Commands);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        context.RegisterCommandProvider(new PermissionCommands());
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    private sealed class PermissionCommands : ICommandProvider
    {
        public IEnumerable<PluginCommand> GetCommands()
        {
            yield return new PluginCommand(
                "test.permission.noop",
                "Plugin.Test.Noop",
                null,
                (_, _) => Task.CompletedTask);
        }
    }
}

/// <summary>注册数据上下文驱动，用于验证插件驱动进入连接类型列表。</summary>
public sealed class DriverPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.driver",
        "Driver Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.DataContextDriver);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        context.RegisterDataContextDriver("test.driver", () => new TestDriver());
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    private sealed class TestDriver : DataContextDriver
    {
        public override string Name => "Test Driver";

        public override string Author => "LinqCode.Tests";

        public override string GetConnectionDescription(IConnectionInfo cxInfo) => cxInfo.Name;

        public override object? CreateContext(IConnectionInfo cxInfo, QueryExecutionManager mgr) => null;
    }
}

/// <summary>注册结果渲染器与语言提供者，用于验证另外两类插件能力。</summary>
public sealed class RendererLanguagePlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.renderer-language",
        "Renderer Language Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.ResultRenderer | PluginCapabilities.Language);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        context.RegisterResultRenderer(new TestRenderer());
        context.RegisterLanguageProvider(new TestLanguage());
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    private sealed class TestRenderer : IResultRenderer
    {
        public string Id => "test.renderer";

        public bool CanRender(LinqCode.Core.Results.ObjectNode node) => false;

        public string Render(LinqCode.Core.Results.ObjectNode node) => string.Empty;
    }

    private sealed class TestLanguage : ILanguageProvider
    {
        public string Id => "test.language";

        public string DisplayNameKey => "Plugin.Test.Language";

        public IReadOnlyList<string> FileExtensions => [".tst"];

        public ILexer CreateLexer() => new TestLexer();

        public LanguageCompileOptions GetCompileOptions() => new("C#", []);
    }

    private sealed class TestLexer : ILexer
    {
        public IReadOnlyList<LexToken> Tokenize(string text) => [];
    }
}

/// <summary>初始化时写计数文件，用于验证懒激活只执行一次。</summary>
public sealed class CountingPlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        "test.counting",
        "Counting Plugin",
        "1.0.0",
        "1.0",
        PluginCapabilities.Commands);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        File.AppendAllText(Path.Combine(context.DataFolder, "init.log"), "init\n");
        context.RegisterCommandProvider(new CountingCommands());
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;

    private sealed class CountingCommands : ICommandProvider
    {
        public IEnumerable<PluginCommand> GetCommands()
        {
            yield return new PluginCommand(
                "test.counting.run",
                "Plugin.Test.Counting",
                null,
                (context, cancellationToken) =>
                    context.ReplaceScriptTextAsync("// counted", cancellationToken));
        }
    }
}
