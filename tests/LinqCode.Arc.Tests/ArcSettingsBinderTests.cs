using LinqCode.Arc.Services.Settings;
using LinqCode.Core.Settings;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>Arc 侧的设置绑定器：键集覆盖整个目录，数字收编与归一化都要正确。</summary>
public sealed class ArcSettingsBinderTests
{
    [Fact]
    public void SupportsEveryCatalogItem()
    {
        var binder = new ArcSettingsBinder(new ArcPreferences());

        // Arc 的偏好记录比 WPF 宽，但恢复快照（AutoSaveSeconds）是 WPF 独有：
        // 除它以外目录里每一条都能落地。这里刻意用全目录比对：
        // 以后往目录里加条目却忘了加绑定，这条测试会先红。
        Assert.All(
            SettingsCatalog.AllItems.Where(item => item.Key != SettingsCatalog.AutoSaveSeconds),
            item => Assert.True(binder.IsSupported(item.Key), item.Key));
        Assert.False(binder.IsSupported(SettingsCatalog.AutoSaveSeconds));
        Assert.False(binder.IsSupported("no.such.key"));
    }

    [Fact]
    public void NormalizesCorruptValuesOnConstruction()
    {
        var binder = new ArcSettingsBinder(new ArcPreferences
        {
            MaxRows = 0,
            MaxDepth = 999,
            MaxStringLength = 5,
            FontSize = 2,
            TabSize = 99,
        });

        Assert.Equal(100, binder.Current.MaxRows);
        Assert.Equal(100, binder.Current.MaxDepth);
        Assert.Equal(1_000, binder.Current.MaxStringLength);
        Assert.Equal(8, binder.Current.FontSize);
        Assert.Equal(8, binder.Current.TabSize);
    }

    [Fact]
    public void EverySupportedKeyReadsBackWhatItWrote()
    {
        var binder = new ArcSettingsBinder(new ArcPreferences());

        var samples = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [SettingsCatalog.Culture] = "en",
            [SettingsCatalog.Theme] = "light",
            [SettingsCatalog.FontSize] = 20d,
            [SettingsCatalog.ShowExplorer] = false,
            [SettingsCatalog.WordWrap] = true,
            [SettingsCatalog.ShowLineNumbers] = false,
            [SettingsCatalog.TabSize] = 2d,
            [SettingsCatalog.UseSpaces] = false,
            [SettingsCatalog.HotReload] = true,
            [SettingsCatalog.ShowResultsPanel] = false,
            [SettingsCatalog.MaxRows] = 2000d,
            [SettingsCatalog.MaxDepth] = 8d,
            [SettingsCatalog.MaxStringLength] = 2048d,
            [SettingsCatalog.ProcessIsolation] = true,
            [SettingsCatalog.SoftCancelMs] = 900d,
            [SettingsCatalog.HardCancelMs] = 1800d,
        };

        foreach (var pair in samples)
        {
            binder.Write(pair.Key, pair.Value);
            Assert.Equal(pair.Value, binder.Read(pair.Key));
        }
    }

    [Fact]
    public void EditorSurfacesAllPagesBecauseArcSupportsEverything()
    {
        var editor = new SettingsEditor(new ArcSettingsBinder(new ArcPreferences()), key => key);

        Assert.Equal(["general", "appearance", "editor", "results"], editor.VisiblePages.Select(page => page.Id));
        Assert.Contains(
            editor.VisiblePages.SelectMany(page => page.Items),
            item => item.Key == SettingsCatalog.ShowExplorer);
    }

    [Fact]
    public void ApplyingRestartItemsMarksDialogForRestart()
    {
        var binder = new ArcSettingsBinder(new ArcPreferences());
        var editor = new SettingsEditor(binder, key => key);

        editor.SetNumber(SettingsCatalog.MaxRows, "5000");
        Assert.True(editor.RestartRequired);

        Assert.True(editor.TryApply(out var changed, out _));
        Assert.Equal([SettingsCatalog.MaxRows], changed);
        Assert.Equal(5000, binder.Current.MaxRows);
    }

    [Fact]
    public void ThemeChoiceAcceptsSystemAndPersistsItVerbatim()
    {
        var binder = new ArcSettingsBinder(new ArcPreferences { Theme = "dark" });
        var editor = new SettingsEditor(binder, key => key);

        Assert.Null(editor.SetChoice(SettingsCatalog.Theme, "system"));
        Assert.True(editor.TryApply(out _, out _));

        // 「跟随系统」不能被解析成当时的明暗再存回去，否则下次启动就不再跟随了。
        Assert.Equal("system", binder.Current.Theme);
    }
}
