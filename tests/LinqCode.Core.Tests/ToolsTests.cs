using System.Diagnostics;
using System.Text.RegularExpressions;
using LinqCode.Core.Tools;
using Xunit;

namespace LinqCode.Core.Tests;

/// <summary>§3.7 工具与运维的内核原语：正则求值器与进程快照。</summary>
public sealed class ToolsTests
{
    [Fact]
    public void EvaluateReturnsMatchesAndNamedGroups()
    {
        var result = RegexTester.Evaluate(@"(?<year>\d{4})-(\d{2})", "2026-11 与 2025-01");

        Assert.True(result.IsValid);
        Assert.Equal(2, result.Count);
        Assert.Equal("2026-11", result.Matches[0].Value);
        Assert.Contains(result.Matches[0].Groups, group => group.Name == "year" && group.Value == "2026");
    }

    [Fact]
    public void EvaluateBuildsReplacementPreview()
    {
        var result = RegexTester.Evaluate(@"(\w+)@(\w+)", "a@b", "$2:$1");

        Assert.True(result.IsValid);
        Assert.Equal("b:a", result.Replacement);
    }

    [Fact]
    public void EvaluateReportsSyntaxErrorInsteadOfThrowing()
    {
        var result = RegexTester.Evaluate("(", "text");

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Empty(result.Matches);
    }

    [Fact]
    public void EvaluateHonorsRegexOptions()
    {
        var result = RegexTester.Evaluate("abc", "ABC", options: RegexOptions.IgnoreCase);

        Assert.True(result.IsValid);
        Assert.Equal(1, result.Count);
    }

    [Fact]
    public void CaptureExcludesCurrentProcessAndFiltersByName()
    {
        var name = Process.GetCurrentProcess().ProcessName;

        Assert.DoesNotContain(ProcessSnapshot.Capture([name]), info => info.Id == Environment.ProcessId);
        Assert.Contains(ProcessSnapshot.Capture([name], excludePid: -1), info => info.Id == Environment.ProcessId);
        Assert.Empty(ProcessSnapshot.Capture(["lp-definitely-not-running"]));
    }

    [Fact]
    public void TryKillReportsMissingProcess()
    {
        Assert.False(ProcessSnapshot.TryKill(int.MaxValue, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }
}
