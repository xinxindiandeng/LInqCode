using System.Windows.Input;
using LinqCode.UI.Editor;
using LinqCode.UI.Mvvm;

namespace LinqCode.UI.Commands;

/// <summary>命令注册表：菜单、快捷键与执行入口共用同一份描述。</summary>
public sealed class CommandRegistry
{
    private readonly Dictionary<string, Registration> _commands = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CommandDescriptor> _metadata = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<Exception>? _onError;

    public CommandRegistry(Action<Exception>? onError = null) => _onError = onError;

    public void Register(CommandDescriptor descriptor, ICommand command)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(command);
        var safe = command as SafeCommand ?? new SafeCommand(command, OnCommandError);
        _commands[descriptor.Id] = new Registration(descriptor, safe);
    }

    /// <summary>只登记菜单/快捷键元数据，执行由编辑器自己负责。</summary>
    public void RegisterMetadata(CommandDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        _metadata[descriptor.Id] = descriptor;
    }

    public bool TryExecute(string id, object? parameter = null)
    {
        if (!_commands.TryGetValue(id, out var registration) ||
            !registration.Command.CanExecute(parameter))
        {
            return false;
        }

        registration.Command.Execute(parameter);
        return true;
    }

    public ICommand? GetCommand(string id) =>
        _commands.TryGetValue(id, out var registration) ? registration.Command : null;

    public CommandDescriptor? GetDescriptor(string id) =>
        _commands.TryGetValue(id, out var registration)
            ? registration.Descriptor
            : _metadata.TryGetValue(id, out var descriptor) ? descriptor : null;

    public KeyGesture? GetShortcut(string id) => GetDescriptor(id)?.Shortcut;

    public IReadOnlyList<CommandDescriptor> GetVisible() =>
        _commands.Values
            .Select(registration => registration.Descriptor)
            .Concat(_metadata.Values)
            .Where(descriptor => descriptor.IsVisible)
            .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
            .ToArray();

    public IReadOnlyList<CommandDescriptor> GetGlobalShortcuts() =>
        GetVisible()
            .Where(descriptor => descriptor.Shortcut is not null && descriptor.IsGlobal && _commands.ContainsKey(descriptor.Id))
            .ToArray();

    public IReadOnlyList<KeyBinding> CreateKeyBindings() =>
        GetGlobalShortcuts()
            .Select(descriptor => new KeyBinding(_commands[descriptor.Id].Command, descriptor.Shortcut!))
            .ToArray();

    public void RegisterEditorCommands()
    {
        RegisterMetadata(new CommandDescriptor(
            CommandIds.Completion,
            "Editor.Completion",
            CodeEditor.CompletionGesture,
            "Editor",
            IsGlobal: false));
        RegisterMetadata(new CommandDescriptor(
            CommandIds.Format,
            "Editor.Format",
            CodeEditor.FormatGesture,
            "Editor",
            IsGlobal: false));
        RegisterMetadata(new CommandDescriptor(
            CommandIds.Rename,
            "Editor.Rename",
            CodeEditor.RenameGesture,
            "Editor",
            IsGlobal: false));
    }

    private void OnCommandError(Exception exception) => _onError?.Invoke(exception);

    private sealed record Registration(CommandDescriptor Descriptor, SafeCommand Command);
}
