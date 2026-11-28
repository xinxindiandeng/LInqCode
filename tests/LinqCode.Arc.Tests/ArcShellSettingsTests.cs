using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Settings;
using Xunit;

namespace LinqCode.Arc.Tests;

/// <summary>壳层开关的取值范围：settings.json 可以手改，越界值不能把编辑器排版带崩。</summary>
public sealed class ArcShellSettingsTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-3, 1)]
    [InlineData(99, 8)]
    [InlineData(2, 2)]
    public void TabSizeIsClampedToEditableRange(int input, int expected)
    {
        var settings = new ArcShellSettings { TabSize = input };

        // AvaloniaEdit 的 IndentationSize 为 0 会直接抛参数异常，这里必须先夹住。
        Assert.Equal(expected, settings.TabSize);
    }

    [Fact]
    public void DefaultsMatchSettingsJson()
    {
        var settings = new ArcShellSettings();
        var preferences = new ArcPreferences();

        // 与 settings.json 里的 EditorSettings.TabSize/UseSpaces 同值：
        // 两边不一致时，用户没改过任何设置，弹窗里也会显示成「被改过」。
        Assert.Equal(4, settings.TabSize);
        Assert.True(settings.UseSpaces);
        Assert.Equal(preferences.TabSize, settings.TabSize);
        Assert.Equal(preferences.UseSpaces, settings.UseSpaces);
    }

    [Fact]
    public void TabSizeNotifiesOncePerRealChange()
    {
        var settings = new ArcShellSettings();
        var changes = 0;
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ArcShellSettings.TabSize))
            {
                changes++;
            }
        };

        settings.TabSize = 2;
        settings.TabSize = 2;

        // 同一个值重复赋值不该再通知：编辑器每次通知都要重绘整个视口。
        Assert.Equal(1, changes);
    }
}
