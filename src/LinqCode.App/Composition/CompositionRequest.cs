using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Results;
using LinqCode.AI;
using LinqCode.Diagnostics;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Drivers.EFCore;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.Runtime.Settings;
using Microsoft.Extensions.Logging;

namespace LinqCode.App.Composition;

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

    /// <summary>
    /// 覆盖结果输出形态；<see langword="null"/> 用界面默认（HTML / Grid 渲染，不算纯文本）。
    /// </summary>
    /// <remarks>
    /// 离屏门禁用它打开结构化网格：纯表格结果因此走 WPF 原生 DataGrid，
    /// 截图不依赖 WebView2（后者在无 GPU 的自动化会话里会崩，截出来是空白）。
    /// 这是宿主本来就有的选择（CLI 组合同样自己传一份），不是测试后门。
    /// </remarks>
    public FormatOptions? ResultsFormat { get; init; }

    /// <summary>端点、模型和密钥引用可用环境变量覆盖，密钥正文仍只走系统凭据库。</summary>
    private static AiModuleOptions CreateAiOptions()
    {
        var defaults = new AiModuleOptions();
        return defaults with
        {
            Endpoint = Environment.GetEnvironmentVariable("LINQCODE_AI_ENDPOINT") ?? defaults.Endpoint,
            Model = Environment.GetEnvironmentVariable("LINQCODE_AI_MODEL") ?? defaults.Model,
            KeyReference = Environment.GetEnvironmentVariable("LINQCODE_AI_KEY_REFERENCE") ?? defaults.KeyReference,
        };
    }
}
