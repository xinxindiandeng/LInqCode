using LinqCode.Core.Settings;
using LinqCode.UI.Dialogs;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>WPF 侧的设置绑定器：键集、类型收编与往返一致性。</summary>
public sealed class SettingsBinderTests
{
    private static UiPreferences Preferences() => new()
    {
        Culture = "zh-Hans",
        ProcessIsolation = true,
        SoftCancelMs = 2000,
        HardCancelMs = 5000,
        Theme = "system",
        ShowResultsPanel = true,
        FontSize = 13,
        WordWrap = false,
        ShowLineNumbers = true,
        TabSize = 4,
        UseSpaces = true,
        HotReload = false,
        MaxRows = 10000,
        MaxDepth = 20,
        MaxStringLength = 1_000_000,
    };

    [Fact]
    public void SupportsEveryItemItAdvertisesAndNothingElse()
    {
        var binder = new UiPreferencesSettingsBinder(Preferences());

        string[] expected =
        [
            SettingsCatalog.Culture,
            SettingsCatalog.Theme,
            SettingsCatalog.FontSize,
            SettingsCatalog.WordWrap,
            SettingsCatalog.ShowLineNumbers,
            SettingsCatalog.TabSize,
            SettingsCatalog.UseSpaces,
            SettingsCatalog.HotReload,
            SettingsCatalog.ShowResultsPanel,
            SettingsCatalog.ShowExplorer,
            SettingsCatalog.MaxRows,
            SettingsCatalog.MaxDepth,
            SettingsCatalog.MaxStringLength,
            SettingsCatalog.ProcessIsolation,
            SettingsCatalog.SoftCancelMs,
            SettingsCatalog.HardCancelMs,
            SettingsCatalog.DefaultLanguage,
            SettingsCatalog.CheckOnStart,
            SettingsCatalog.AutoSaveSeconds,
            SettingsCatalog.RecentLimit,
            SettingsCatalog.ShowStatusBar,
            SettingsCatalog.ToGrid,
            SettingsCatalog.AutoGenerateHeadings,
            SettingsCatalog.HighlightCurrentLine,
            SettingsCatalog.ShowWhitespace,
            SettingsCatalog.IndentGuides,
            SettingsCatalog.AutoCloseBrackets,
        ];

        Assert.Equal(expected.OrderBy(key => key), expected.Where(binder.IsSupported).OrderBy(key => key));

        Assert.False(binder.IsSupported("no.such.key"));
    }

    [Fact]
    public void EverySupportedKeyReadsBackWhatItWrote()
    {
        var binder = new UiPreferencesSettingsBinder(Preferences());

        var samples = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [SettingsCatalog.Culture] = "en",
            [SettingsCatalog.Theme] = "dark",
            [SettingsCatalog.FontSize] = 18d,
            [SettingsCatalog.WordWrap] = true,
            [SettingsCatalog.ShowLineNumbers] = false,
            [SettingsCatalog.TabSize] = 2d,
            [SettingsCatalog.UseSpaces] = false,
            [SettingsCatalog.HotReload] = true,
            [SettingsCatalog.ShowResultsPanel] = false,
            [SettingsCatalog.ShowExplorer] = false,
            [SettingsCatalog.MaxRows] = 5000d,
            [SettingsCatalog.MaxDepth] = 32d,
            [SettingsCatalog.MaxStringLength] = 500_000d,
            [SettingsCatalog.ProcessIsolation] = false,
            [SettingsCatalog.SoftCancelMs] = 1500d,
            [SettingsCatalog.HardCancelMs] = 9000d,
        };

        foreach (var pair in samples)
        {
            binder.Write(pair.Key, pair.Value);
            Assert.Equal(pair.Value, binder.Read(pair.Key));
        }
    }

    [Fact]
    public void NumbersAreRoundedIntoIntegerSettings()
    {
        var binder = new UiPreferencesSettingsBinder(Preferences());

        // 目录里数字项是 double，settings.json 里是 int：8.6 存成 9 而不是截断成 8。
        binder.Write(SettingsCatalog.MaxDepth, 8.6d);
        Assert.Equal(9, binder.Current.MaxDepth);

        binder.Write(SettingsCatalog.MaxRows, 3000d);
        Assert.Equal(3000, binder.Current.MaxRows);
    }

    [Fact]
    public void WritingUnknownKeyLeavesPreferencesUntouched()
    {
        var binder = new UiPreferencesSettingsBinder(Preferences());
        var before = binder.Current;

        binder.Write("no.such.key", "x");

        Assert.Same(before, binder.Current);
        Assert.Null(binder.Read("no.such.key"));
    }

    [Fact]
    public void EditorAppliesThroughBinderAndOnlyChangedKeysLand()
    {
        var binder = new UiPreferencesSettingsBinder(Preferences());
        var editor = new SettingsEditor(binder, key => key);

        Assert.Null(editor.SetChoice(SettingsCatalog.Theme, "dark"));
        Assert.Null(editor.SetNumber(SettingsCatalog.FontSize, "16"));

        Assert.True(editor.TryApply(out var changed, out var errorKey));

        Assert.Null(errorKey);
        Assert.Equal([SettingsCatalog.Theme, SettingsCatalog.FontSize], changed);
        Assert.Equal("dark", binder.Current.Theme);
        Assert.Equal(16d, binder.Current.FontSize);
        Assert.Equal(2000, binder.Current.SoftCancelMs);
    }

    [Fact]
    public void EditorShowsWpfPagesOnly()
    {
        var editor = new SettingsEditor(new UiPreferencesSettingsBinder(Preferences()), key => key);

        // 两个前端现在支持同一份目录，可见页也一致。
        Assert.Equal(["general", "appearance", "editor", "results"], editor.VisiblePages.Select(page => page.Id));

        var appearance = editor.VisiblePages.Single(page => page.Id == "appearance");
        Assert.Equal(
            [SettingsCatalog.Theme, SettingsCatalog.FontSize, SettingsCatalog.ShowExplorer, SettingsCatalog.ShowStatusBar],
            appearance.Items.Select(item => item.Key));
    }

    [Fact]
    public void ConstrainedItemsReportErrorsInsteadOfSilentlyClamping()
    {
        var editor = new SettingsEditor(new UiPreferencesSettingsBinder(Preferences()), key => key);

        Assert.Equal(SettingsEditor.InvalidRange, editor.SetNumber(SettingsCatalog.FontSize, "100"));
        Assert.Equal(SettingsEditor.InvalidNumber, editor.SetNumber(SettingsCatalog.FontSize, "big"));

        editor.SetNumber(SettingsCatalog.SoftCancelMs, "4000");
        editor.SetNumber(SettingsCatalog.HardCancelMs, "3000");
        Assert.Equal(SettingsEditor.InvalidHardCancel, editor.Validate());
    }
}
