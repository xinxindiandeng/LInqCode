using System.Globalization;
using LinqCode.Localization;
using LinqCode.UI.Editor;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>补全说明面板的分类与重载标签要跟随语言，不能在英文界面露出中文分类名。</summary>
public sealed class CompletionVisualsLocalizationTests
{
    [Fact]
    public void KindLabelUsesResourceTextAndKeepsUnknownKind()
    {
        var english = Localizer.Create(CultureInfo.GetCultureInfo("en-US"));
        var chinese = Localizer.Create(CultureInfo.GetCultureInfo("zh-Hans"));

        Assert.Equal("Class", CompletionVisuals.KindLabel("Class", english));
        Assert.Equal("Local variable", CompletionVisuals.KindLabel("Local", english));
        Assert.Equal("类", CompletionVisuals.KindLabel("Class", chinese));
        Assert.Equal("局部变量", CompletionVisuals.KindLabel("Local", chinese));
        Assert.Equal("CustomKind", CompletionVisuals.KindLabel("CustomKind", english));
    }
}
