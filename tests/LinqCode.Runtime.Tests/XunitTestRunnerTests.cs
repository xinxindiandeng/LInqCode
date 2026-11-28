using LinqCode.Runtime.Testing;
using Xunit;

namespace LinqCode.Runtime.Tests;

/// <summary>
/// 反射式测试运行器的发现与计数：属性按类型名匹配（不绑 xunit 版本），
/// 所以这里用同名假属性就能验证，无需真的引 xunit runner。
/// </summary>
public sealed class XunitTestRunnerTests
{
    [Xunit.Fact]
    public void RunsFactsTheoriesAndCountsOutcomes()
    {
        var output = new List<string>();

        var summary = XunitTestRunner.Run([typeof(SampleTests), typeof(SkippedSampleTests)], output.Add);

        Assert.Equal(4, summary.Passed);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(2, summary.Skipped);
        Assert.Equal(7, summary.Total);
        Assert.Contains(output, line => line.Contains("共 7 个测试", StringComparison.Ordinal));
        Assert.Contains(output, line => line.StartsWith("✗ ", StringComparison.Ordinal));
    }

    /// <summary>与 <see cref="Xunit.FactAttribute"/> 同名，靠类型名命中。</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class FactAttribute : Attribute
    {
        public string? Skip { get; set; }
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class TheoryAttribute : Attribute
    {
        public string? Skip { get; set; }
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    private sealed class InlineDataAttribute : Attribute
    {
        public InlineDataAttribute(params object?[] data) => Data = data;

        public object?[] Data { get; }
    }

    public sealed class SampleTests
    {
        [Fact]
        public void Passes()
        {
        }

        [Fact]
        public Task PassesAsync() => Task.CompletedTask;

        [Theory]
        [InlineData(1, "a")]
        [InlineData(2, "b")]
        public void AddsWithInlineData(int left, string right) => Assert.False(string.IsNullOrEmpty(right));

        [Fact]
        public void Fails() => throw new InvalidOperationException("boom");
    }

    public sealed class SkippedSampleTests
    {
        [Fact(Skip = "尚未实现")]
        public void SkippedFact()
        {
        }

        [Theory]
        public void TheoryWithoutInlineData(int value)
        {
        }
    }
}
