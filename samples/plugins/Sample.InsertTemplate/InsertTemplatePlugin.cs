using LinqCode.Abstractions.Plugins;
using LinqCode.Extensibility;

namespace Sample.InsertTemplate;

public sealed class InsertTemplatePlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        Id: "sample.insert-template",
        Name: "Insert Template",
        Version: "1.0.0",
        ApiVersion: "1.0",
        Capabilities: PluginCapabilities.Commands);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        context.RegisterCommandProvider(new TemplateCommands(context));
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}

internal sealed class TemplateCommands : ICommandProvider
{
    private readonly IPluginContext _context;

    public TemplateCommands(IPluginContext context) => _context = context;

    public IEnumerable<PluginCommand> GetCommands()
    {
        yield return new PluginCommand(
            Id: "sample.insert-template.hello",
            TextKey: "Plugin.InsertTemplate.Hello",
            DefaultGesture: null,
            Execute: ExecuteAsync);
    }

    private async Task ExecuteAsync(PluginCommandContext command, CancellationToken cancellationToken)
    {
        const string template = "void Hello() => Console.WriteLine(\"Hello\");";
        await command.ReplaceScriptTextAsync(template, cancellationToken).ConfigureAwait(false);
        _context.Logger.Info("已插入示例模板");
    }
}
