using LinqCode.Abstractions.Modules;
using Xunit;

namespace LinqCode.Modularity.Tests;

/// <summary>
/// <c>modules.runtime</c> 回退开关（审计 P0 缺口）：出问题时把 LINQCODE_MODULES_RUNTIME 设成 legacy，
/// 组合根跳过模块启动激活，不必回滚二进制。
/// </summary>
public sealed class ModuleRuntimeSwitchTests
{
    [Theory]
    [InlineData("legacy", ModuleRuntime.Legacy)]
    [InlineData("LEGACY", ModuleRuntime.Legacy)]
    [InlineData(" legacy ", ModuleRuntime.Legacy)]
    [InlineData("v2", ModuleRuntime.V2)]
    [InlineData("", ModuleRuntime.V2)]
    [InlineData(null, ModuleRuntime.V2)]
    [InlineData("unknown", ModuleRuntime.V2)]
    public void ParseFallsBackToV2UnlessExplicitlyLegacy(string? value, ModuleRuntime expected)
    {
        Assert.Equal(expected, ModuleRuntimeSwitch.Parse(value));
    }

    [Fact]
    public void TokenRoundTrips()
    {
        Assert.Equal(ModuleRuntime.Legacy, ModuleRuntimeSwitch.Parse(ModuleRuntimeSwitch.ToToken(ModuleRuntime.Legacy)));
        Assert.Equal(ModuleRuntime.V2, ModuleRuntimeSwitch.Parse(ModuleRuntimeSwitch.ToToken(ModuleRuntime.V2)));
    }

    [Fact]
    public async Task LegacyRuntimeSkipsStartupActivation()
    {
        var (module, registration) = TestModules.Create("test.legacy");

        using var harness = new ModuleHarness(ModuleRuntime.Legacy, registration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        Assert.Equal(ModuleState.Registered, harness.Manager.GetState("test.legacy"));
        Assert.Equal(0, module.InitializeCount);
    }

    [Fact]
    public async Task DefaultRuntimeActivatesModules()
    {
        var (module, registration) = TestModules.Create("test.v2");

        using var harness = new ModuleHarness(registration);
        await harness.Manager.ActivateStartupAsync(CancellationToken.None);

        Assert.Equal(ModuleState.Active, harness.Manager.GetState("test.v2"));
        Assert.Equal(1, module.InitializeCount);
    }
}
