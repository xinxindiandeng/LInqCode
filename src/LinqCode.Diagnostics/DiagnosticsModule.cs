using LinqCode.Abstractions.Modules;
using LinqCode.Diagnostics.ErrorReporting;

namespace LinqCode.Diagnostics;

/// <summary>诊断模块只在打开面板/导出时激活；错误捕捉本身由常驻 Reporter 完成，不依赖本模块。</summary>
public sealed class DiagnosticsModule : IModule
{
    public const string ModuleId = DiagnosticsContract.ModuleId;

    public static ModuleDescriptor Descriptor { get; } = new(
        ModuleId,
        "Diagnostics",
        "1.0.0",
        "1.0",
        ModuleKind.Builtin,
        ModuleUnloadPolicy.Never,
        [
            new ActivationEvent(ActivationKind.Command, DiagnosticsContract.OpenCommand),
            new ActivationEvent(ActivationKind.Panel, DiagnosticsContract.PanelTarget),
        ],
        [
            new ModuleContribution("commands", DiagnosticsContract.OpenCommand, "Diagnostics"),
        ],
        Array.Empty<ModuleDependency>(),
        ["diagnostics"]);

    ModuleDescriptor IModule.Descriptor => Descriptor;

    public ValueTask InitializeAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        context.Contributions.Register(
            ModuleId,
            new ModuleContribution("commands", DiagnosticsContract.OpenCommand, "Diagnostics"));
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
