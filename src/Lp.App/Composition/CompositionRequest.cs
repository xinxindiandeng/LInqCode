using Lp.Abstractions.Modules;
using Lp.AI;
using Lp.Diagnostics;
using Lp.Diagnostics.ErrorReporting;
using Lp.Drivers.EFCore;
using Lp.Localization;
using Lp.Platform.Abstractions;
using Lp.Runtime.Settings;
using Microsoft.Extensions.Logging;

namespace Lp.App.Composition;

/// <summary>启动引导已经完成的进程级依赖；组合根不再重复创建它们。</summary>
public sealed class CompositionRequest
{
    public required IAppPaths Paths { get; init; }

    public required SettingsStore SettingsStore { get; init; }

    public required AppSettings Settings { get; init; }

    public required string Theme { get; init; }

    public required ILocalizer Localizer { get; init; }

    public required ILoggerFactory LoggerFactory { get; init; }

    public required IErrorReporter Reporter { get; init; }

    public required IPlatformServices Platform { get; init; }

    public IReadOnlyList<ModuleRegistration> Modules { get; init; } =
    [
        new ModuleRegistration(EfCoreModule.Descriptor, _ => new EfCoreModule()),
        new ModuleRegistration(DiagnosticsModule.Descriptor, _ => new DiagnosticsModule()),
        AiModule.CreateRegistration(CreateAiOptions()),
    ];

    /// <summary>端点、模型和密钥引用可用环境变量覆盖，密钥正文仍只走系统凭据库。</summary>
    private static AiModuleOptions CreateAiOptions()
    {
        var defaults = new AiModuleOptions();
        return defaults with
        {
            Endpoint = Environment.GetEnvironmentVariable("LP_AI_ENDPOINT") ?? defaults.Endpoint,
            Model = Environment.GetEnvironmentVariable("LP_AI_MODEL") ?? defaults.Model,
            KeyReference = Environment.GetEnvironmentVariable("LP_AI_KEY_REFERENCE") ?? defaults.KeyReference,
        };
    }
}
