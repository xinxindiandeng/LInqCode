using System.Globalization;
using System.Windows.Input;
using LinqCode.Localization;
using LinqCode.UI.Commands;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Mvvm;
using Xunit;

namespace LinqCode.UI.Tests;

public sealed class CommandPaletteTests
{
    [Fact]
    public void PaletteListsOnlyExecutableCommands()
    {
        var registry = new CommandRegistry();
        registry.Register(
            new CommandDescriptor(CommandIds.SaveQuery, "Menu.File.Save", new KeyGesture(Key.S, ModifierKeys.Control)),
            new RelayCommand(() => { }));
        registry.RegisterEditorCommands();
        var localizer = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

        var items = CommandPaletteItem.Create(registry, localizer);

        var item = Assert.Single(items);
        Assert.Equal(CommandIds.SaveQuery, item.Id);
        Assert.Equal(localizer["Menu.File.Save"], item.Label);
        Assert.Equal("Ctrl+S", item.Shortcut);
    }

    [Fact]
    public void InvisibleCommandsStayOutOfThePalette()
    {
        var registry = new CommandRegistry();
        registry.Register(
            new CommandDescriptor(CommandIds.SaveQuery, "Menu.File.Save", IsVisible: false),
            new RelayCommand(() => { }));
        registry.Register(new CommandDescriptor(CommandIds.OpenQuery, "Menu.File.Open"), new RelayCommand(() => { }));
        var localizer = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

        var item = Assert.Single(CommandPaletteItem.Create(registry, localizer));

        Assert.Equal(CommandIds.OpenQuery, item.Id);
    }

    [Theory]
    [InlineData(ModifierKeys.None, Key.F5, "F5")]
    [InlineData(ModifierKeys.Control, Key.S, "Ctrl+S")]
    [InlineData(ModifierKeys.Control | ModifierKeys.Shift, Key.N, "Ctrl+Shift+N")]
    [InlineData(ModifierKeys.Alt, Key.Left, "Alt+Left")]
    [InlineData(ModifierKeys.Control | ModifierKeys.Alt, Key.OemComma, "Ctrl+Alt+OemComma")]
    public void ShortcutTextUsesMenuNotation(ModifierKeys modifiers, Key key, string expected)
    {
        var registry = new CommandRegistry();
        registry.Register(
            new CommandDescriptor("test.command", "Menu.File.Save", new KeyGesture(key, modifiers)),
            new RelayCommand(() => { }));

        var item = Assert.Single(CommandPaletteItem.Create(registry, Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"))));

        Assert.Equal(expected, item.Shortcut);
    }

    [Fact]
    public void MatchesLabelOrIdIgnoringCase()
    {
        var item = new CommandPaletteItem(CommandIds.SaveQuery, "保存", "Ctrl+S");

        Assert.True(item.Matches(string.Empty));
        Assert.True(item.Matches("保存"));
        Assert.True(item.Matches("SAVE"));
        Assert.False(item.Matches("运行"));
    }
}
