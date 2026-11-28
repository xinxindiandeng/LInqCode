using System.Windows.Input;
using LinqCode.UI.Commands;
using LinqCode.UI.Editor;
using LinqCode.UI.Mvvm;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class CommandRegistryTests
{
    [Fact]
    public void ThrowingCommandIsContained()
    {
        var errors = new List<Exception>();
        var registry = new CommandRegistry(errors.Add);
        registry.Register(
            new CommandDescriptor("test.fail", "Test.Fail"),
            new RelayCommand(() => throw new InvalidOperationException("boom")));

        var executed = registry.TryExecute("test.fail");

        Assert.True(executed);
        Assert.IsType<InvalidOperationException>(Assert.Single(errors));
    }

    [Fact]
    public void CanExecuteFailureIsContained()
    {
        var errors = new List<Exception>();
        var registry = new CommandRegistry(errors.Add);
        registry.Register(
            new CommandDescriptor("test.canfail", "Test.CanFail"),
            new RelayCommand(() => { }, () => throw new InvalidOperationException("can")));

        Assert.False(registry.TryExecute("test.canfail"));
        Assert.Single(errors);
    }

    [Fact]
    public void VisibleFilterKeepsHiddenCommandsOut()
    {
        var registry = new CommandRegistry();
        registry.Register(
            new CommandDescriptor("test.visible", "Test.Visible"),
            new RelayCommand(() => { }));
        registry.Register(
            new CommandDescriptor("test.hidden", "Test.Hidden", IsVisible: false),
            new RelayCommand(() => { }));

        var visible = registry.GetVisible();

        Assert.Contains(visible, descriptor => descriptor.Id == "test.visible");
        Assert.DoesNotContain(visible, descriptor => descriptor.Id == "test.hidden");
    }

    [Fact]
    public void ShortcutsMatchEditorGesturesAndStayUnique()
    {
        var registry = new CommandRegistry();
        registry.Register(
            new CommandDescriptor(CommandIds.NewQuery, "Menu.File.New", new KeyGesture(Key.N, ModifierKeys.Control)),
            new RelayCommand(() => { }));
        registry.RegisterEditorCommands();

        var completion = registry.GetShortcut(CommandIds.Completion);
        Assert.NotNull(completion);
        Assert.Equal(CodeEditor.CompletionGesture.Key, completion.Key);
        Assert.Equal(CodeEditor.CompletionGesture.Modifiers, completion.Modifiers);

        var format = registry.GetShortcut(CommandIds.Format);
        Assert.NotNull(format);
        Assert.Equal(CodeEditor.FormatGesture.Key, format.Key);
        Assert.Equal(CodeEditor.FormatGesture.Modifiers, format.Modifiers);

        var rename = registry.GetShortcut(CommandIds.Rename);
        Assert.NotNull(rename);
        Assert.Equal(CodeEditor.RenameGesture.Key, rename.Key);

        var shortcuts = registry.GetVisible()
            .Where(descriptor => descriptor.Shortcut is not null)
            .Select(descriptor => (descriptor.Shortcut!.Key, descriptor.Shortcut.Modifiers))
            .ToArray();
        Assert.Equal(shortcuts.Length, shortcuts.Distinct().Count());
    }
}
