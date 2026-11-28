namespace LinqCode.Abstractions.Modules;

/// <summary>组合根使用的模块运行时实现；用于出问题时的回退开关。</summary>
public enum ModuleRuntime
{
    /// <summary>默认实现：按依赖图激活模块、租约与卸载都生效。</summary>
    V2,

    /// <summary>回退：只保留容器注册的服务，跳过模块启动激活（等价于引入内核之前的行为）。</summary>
    Legacy,
}

/// <summary>
/// <c>modules.runtime</c> 开关的解析。值来自环境变量，避免为了回退还要改设置文件或重装。
/// 未知值一律按 <see cref="ModuleRuntime.V2"/> 处理——回退开关只在明确要求时才生效。
/// </summary>
public static class ModuleRuntimeSwitch
{
    public const string EnvironmentVariable = "LINQCODE_MODULES_RUNTIME";

    public const string LegacyToken = "legacy";

    public const string V2Token = "v2";

    public static ModuleRuntime FromEnvironment() =>
        Parse(Environment.GetEnvironmentVariable(EnvironmentVariable));

    public static ModuleRuntime Parse(string? value) =>
        string.Equals(value?.Trim(), LegacyToken, StringComparison.OrdinalIgnoreCase)
            ? ModuleRuntime.Legacy
            : ModuleRuntime.V2;

    public static string ToToken(ModuleRuntime runtime) =>
        runtime == ModuleRuntime.Legacy ? LegacyToken : V2Token;
}
