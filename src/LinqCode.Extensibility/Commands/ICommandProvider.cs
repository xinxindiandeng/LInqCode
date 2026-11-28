namespace LinqCode.Extensibility;

/// <summary>命令插件：返回一组命令，宿主负责挂到菜单/工具栏/命令面板。</summary>
public interface ICommandProvider
{
    IEnumerable<PluginCommand> GetCommands();
}

public sealed record PluginCommand(
    string Id,
    string TextKey,
    string? DefaultGesture,
    Func<PluginCommandContext, CancellationToken, Task> Execute);

public sealed record PluginCommandContext(
    string? CurrentFilePath,
    string? CurrentScriptText,
    Func<string, CancellationToken, Task> ReplaceScriptTextAsync);
