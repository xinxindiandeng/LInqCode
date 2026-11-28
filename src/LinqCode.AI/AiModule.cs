using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.AI;

/// <summary>AI 是懒加载内置模块：打开面板/命令才激活，v1 不承诺卸载。</summary>
public sealed class AiModule : IModule
{
    public const string ModuleId = AiContract.ModuleId;
    public const string OpenCommand = AiContract.OpenCommand;
    public const string PanelTarget = AiContract.PanelTarget;
    public const string MenuAnchor = "Menu.AI.Assistant";

    public static ModuleDescriptor Descriptor { get; } = new(
        ModuleId,
        "AI Assistant",
        "1.0.0",
        "1.0",
        ModuleKind.Builtin,
        ModuleUnloadPolicy.Never,
        [
            new ActivationEvent(ActivationKind.Command, OpenCommand),
            new ActivationEvent(ActivationKind.Panel, PanelTarget),
        ],
        [
            new ModuleContribution("commands", OpenCommand, "AI Assistant"),
            new ModuleContribution("panels", PanelTarget, "AI"),
        ],
        Array.Empty<ModuleDependency>(),
        ["ai"]);

    ModuleDescriptor IModule.Descriptor => Descriptor;

    public static ModuleRegistration CreateRegistration(AiModuleOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new ModuleRegistration(
            Descriptor,
            _ => new AiModule(),
            services => services.AddLpAi(options));
    }

    public ValueTask InitializeAsync(IModuleContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var contribution in Descriptor.Contributions)
        {
            context.Contributions.Register(ModuleId, contribution);
        }

        context.Logger.Info("AI 模块已激活");
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}