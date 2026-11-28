using LinqCode.Abstractions.Modules;

namespace LinqCode.Modularity;

public sealed class ModuleOptions
{
    public string StateRoot { get; init; } = string.Empty;

    public string StateFileName { get; init; } = "modules-state.json";

    /// <summary>运行时实现；<see cref="ModuleRuntime.Legacy"/> 时跳过启动激活，作为回退通道。</summary>
    public ModuleRuntime Runtime { get; init; } = ModuleRuntime.V2;

    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan FailureWindow { get; init; } = TimeSpan.FromMinutes(1);

    public int FailureThreshold { get; init; } = 3;

    public bool Enabled { get; init; } = true;
}
