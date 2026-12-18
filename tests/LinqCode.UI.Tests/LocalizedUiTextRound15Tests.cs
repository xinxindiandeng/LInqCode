using System.Globalization;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Results;
using LinqCode.Localization;
using LinqCode.UI.Debugging;
using LinqCode.UI.Localization;
using LinqCode.UI.Results;
using LinqCode.UI.Shell;
using Xunit;

namespace LinqCode.UI.Tests;

/// <summary>WPF 壳层残留的固定中文文案（运行时注记、调试位置、AI 端口、控件命令错误）必须跟随当前语言。</summary>
public sealed class LocalizedUiTextRound15Tests
{
    [Fact]
    public void RuntimeAndDebugLabelsFollowActiveCulture()
    {
        using (HubFor("en-US"))
        {
            Assert.Equal(
                ".NET 8.0 (no reference pack)",
                new RuntimeOption(".NET 8.0", "8.0", HasReferencePack: false).DisplayLabel);
            Assert.Equal(".NET 8.0", new RuntimeOption(".NET 8.0", "8.0").DisplayLabel);
            Assert.Equal("[External code]", Frame().Location);
        }

        using (HubFor("zh-Hans"))
        {
            Assert.Equal(
                ".NET 8.0（无引用包）",
                new RuntimeOption(".NET 8.0", "8.0", HasReferencePack: false).DisplayLabel);
            Assert.Equal("[外部代码]", Frame().Location);
        }
    }

    [Fact]
    public void ControlCommandErrorsUseEnglishResources()
    {
        using var _ = HubFor("en-US");

        Assert.Equal("The results view returned no content.", ControlCommandScript.Parse("   ").Error);
        Assert.Equal(
            "The results view returned unparseable content: <html>",
            ControlCommandScript.Parse("<html>").Error);
        Assert.Equal(
            "The results view returned an unexpected format: [1]",
            ControlCommandScript.Parse("[1]").Error);

        var script = ControlCommandScript.Build(new ControlCommand(ControlCommandKind.Focus, "lpctl-1"));
        Assert.Contains("error: \"Element not found on page: \" + id", script, StringComparison.Ordinal);

        using (HubFor("zh-Hans"))
        {
            Assert.Equal("结果区没有返回任何内容。", ControlCommandScript.Parse(string.Empty).Error);
        }
    }

    [Fact]
    public async Task ShellAiPortsReportLocalizedMessages()
    {
        using var _ = HubFor("en-US");

        var result = await new ShellScriptRunner().RunAsync(CancellationToken.None);
        Assert.False(result.Success);
        Assert.Equal("This host does not support script execution.", result.Output);

        var workspace = new ShellScriptWorkspace();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => workspace.ApplyTextAsync("x = 1", CancellationToken.None));
        Assert.Equal("No script is open", exception.Message);
    }

    private static DebugFrameItem Frame() =>
        new(new DebugStackFrame(1, "Main", null, 0, 0), 0);

    private static IDisposable HubFor(string culture)
    {
        var previous = LocalizationHub.Current;
        LocalizationHub.Current = Localizer.Create(CultureInfo.GetCultureInfo(culture));
        return new RestoreHub(previous);
    }

    private sealed class RestoreHub(ILocalizer? previous) : IDisposable
    {
        public void Dispose() => LocalizationHub.Current = previous;
    }
}
