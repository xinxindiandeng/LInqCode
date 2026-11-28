using LinqCode.Core.Settings;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>设置弹窗的编辑逻辑：草稿、校验、应用、重置——两个前端共用这一份行为。</summary>
public sealed class SettingsEditorTests
{
    /// <summary>内存绑定器：只支持给定 key，记录每次写入。</summary>
    private sealed class FakeBinder(params string[] supported) : ISettingsBinder
    {
        private readonly HashSet<string> _supported = new(supported, StringComparer.Ordinal);

        public Dictionary<string, object?> Values { get; } = new(StringComparer.Ordinal);

        public List<string> Writes { get; } = [];

        public bool IsSupported(string key) => _supported.Contains(key);

        public object? Read(string key) => Values.GetValueOrDefault(key);

        public void Write(string key, object? value)
        {
            Writes.Add(key);
            Values[key] = value;
        }
    }

    private static SettingsEditor CreateEditor(FakeBinder binder) =>
        new(binder, key => key);

    private static FakeBinder AllKeysBinder() =>
        new(SettingsCatalog.AllItems.Select(item => item.Key).ToArray());

    [Fact]
    public void ConstructorReadsBinderValuesAndCoercesThem()
    {
        var binder = new FakeBinder(SettingsCatalog.FontSize, SettingsCatalog.Theme);
        binder.Values[SettingsCatalog.FontSize] = 999d;
        binder.Values[SettingsCatalog.Theme] = "neon";

        var editor = CreateEditor(binder);

        // 越界字号夹到 32、非法主题回落到第一个选项：一份坏配置不该让弹窗显示出界值。
        Assert.Equal(32d, editor.Value(SettingsCatalog.FontSize));
        Assert.Equal("system", editor.Value(SettingsCatalog.Theme));
    }

    [Fact]
    public void MissingValuesFallBackToCatalogDefaults()
    {
        var binder = new FakeBinder(SettingsCatalog.FontSize, SettingsCatalog.WordWrap);
        var editor = CreateEditor(binder);

        Assert.Equal(13d, editor.Value(SettingsCatalog.FontSize));
        Assert.Equal(false, editor.Value(SettingsCatalog.WordWrap));
        Assert.False(editor.HasChanges);
    }

    [Fact]
    public void EditingFlagsChangeAndRestartRequirement()
    {
        var editor = CreateEditor(AllKeysBinder());

        Assert.Null(editor.SetChoice(SettingsCatalog.Theme, "dark"));
        Assert.True(editor.HasChanges);
        Assert.False(editor.RestartRequired);

        Assert.Null(editor.SetChoice(SettingsCatalog.Culture, "en"));
        Assert.True(editor.RestartRequired);
    }

    [Fact]
    public void SetNumberRejectsGarbageAndOutOfRange()
    {
        var editor = CreateEditor(AllKeysBinder());

        Assert.Equal(SettingsEditor.InvalidNumber, editor.SetNumber(SettingsCatalog.FontSize, "abc"));
        Assert.Equal(SettingsEditor.InvalidRange, editor.SetNumber(SettingsCatalog.FontSize, "99"));
        Assert.False(editor.HasChanges);

        Assert.Null(editor.SetNumber(SettingsCatalog.FontSize, "15"));
        Assert.Equal(15d, editor.Value(SettingsCatalog.FontSize));
    }

    [Fact]
    public void SetNumberAcceptsDecimalAndRejectsThousandsSeparator()
    {
        var editor = CreateEditor(AllKeysBinder());

        Assert.Null(editor.SetNumber(SettingsCatalog.FontSize, "13.5"));
        Assert.Equal(13.5d, editor.Value(SettingsCatalog.FontSize));

        // 「10,000」在固定区域里是含混输入，宁可让用户改，也不猜他想表达什么。
        Assert.Equal(SettingsEditor.InvalidNumber, editor.SetNumber(SettingsCatalog.MaxRows, "10,000"));
    }

    [Fact]
    public void SetChoiceIgnoresUnknownValueInsteadOfBlankingIt()
    {
        var editor = CreateEditor(AllKeysBinder());

        Assert.Null(editor.SetChoice(SettingsCatalog.Theme, "neon"));
        Assert.Equal("system", editor.Value(SettingsCatalog.Theme));
        Assert.False(editor.HasChanges);
    }

    [Fact]
    public void ApplyWritesOnlyChangedKeys()
    {
        var binder = AllKeysBinder();
        var editor = CreateEditor(binder);

        editor.SetChoice(SettingsCatalog.Theme, "dark");
        editor.SetToggle(SettingsCatalog.WordWrap, true);

        Assert.True(editor.TryApply(out var changed, out var errorKey));

        Assert.Null(errorKey);
        Assert.Equal([SettingsCatalog.Theme, SettingsCatalog.WordWrap], changed);
        Assert.Equal(changed, binder.Writes);
        Assert.Equal("dark", binder.Values[SettingsCatalog.Theme]);
        Assert.False(editor.HasChanges);

        // 第二次应用没有改动，就不该再写一遍盘。
        Assert.True(editor.TryApply(out var again, out _));
        Assert.Empty(again);
        Assert.Equal(2, binder.Writes.Count);
    }

    [Fact]
    public void HardTimeoutBelowSoftBlocksApply()
    {
        var binder = AllKeysBinder();
        var editor = CreateEditor(binder);

        editor.SetNumber(SettingsCatalog.SoftCancelMs, "5000");
        editor.SetNumber(SettingsCatalog.HardCancelMs, "1000");

        Assert.Equal(SettingsEditor.InvalidHardCancel, editor.Validate());
        Assert.False(editor.TryApply(out var changed, out var errorKey));
        Assert.Equal(SettingsEditor.InvalidHardCancel, errorKey);
        Assert.Empty(changed);
        Assert.Empty(binder.Writes);
    }

    [Fact]
    public void ResetAllRestoresDefaultsAndClearsChanges()
    {
        var editor = CreateEditor(AllKeysBinder());

        editor.SetChoice(SettingsCatalog.Theme, "dark");
        editor.SetNumber(SettingsCatalog.FontSize, "20");

        editor.ResetAll();

        Assert.Equal("system", editor.Value(SettingsCatalog.Theme));
        Assert.Equal(13d, editor.Value(SettingsCatalog.FontSize));
        Assert.False(editor.HasChanges);
        Assert.True(editor.IsDefault(SettingsCatalog.FontSize));
    }

    [Fact]
    public void DiscardDropsDraftChanges()
    {
        var binder = AllKeysBinder();
        binder.Values[SettingsCatalog.Theme] = "light";
        var editor = CreateEditor(binder);

        editor.SetChoice(SettingsCatalog.Theme, "dark");
        editor.Discard();

        Assert.Equal("light", editor.Value(SettingsCatalog.Theme));
        Assert.False(editor.HasChanges);
    }

    [Fact]
    public void SearchReselectsFirstVisiblePageWhenCurrentPageIsFilteredOut()
    {
        var editor = CreateEditor(AllKeysBinder());
        editor.SelectedPageId = "results";

        editor.SearchText = "fONT";

        // 「字体」在「外观」页：搜索把当前页过滤掉后，必须自动落到还有内容的页，
        // 否则右侧会是一片空白且用户不知道要不要再点一次分类。
        Assert.Equal("appearance", editor.SelectedPageId);
        Assert.Equal([SettingsCatalog.FontSize], editor.Items.Select(item => item.Key));
    }

    [Fact]
    public void TextFormatsWholeNumbersWithoutDecimals()
    {
        var editor = CreateEditor(AllKeysBinder());

        Assert.Equal("13", editor.Text(SettingsCatalog.FontSize));

        editor.SetNumber(SettingsCatalog.FontSize, "13.5");
        Assert.Equal("13.5", editor.Text(SettingsCatalog.FontSize));
    }

    [Fact]
    public void UnsupportedItemsStayHiddenAndUntouched()
    {
        var binder = new FakeBinder(SettingsCatalog.Theme);
        var editor = CreateEditor(binder);

        Assert.Equal(["appearance"], editor.VisiblePages.Select(page => page.Id));
        Assert.Null(editor.SetToggle(SettingsCatalog.WordWrap, true));
        Assert.False(editor.HasChanges);
        Assert.Empty(binder.Writes);
    }
}
