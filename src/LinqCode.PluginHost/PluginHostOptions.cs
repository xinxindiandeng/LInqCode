using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.Plugins;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.PluginHost.Discovery;
using Microsoft.Extensions.Logging;

namespace LinqCode.PluginHost;

/// <summary>
/// 宿主配置。用 record 是为了让组合根先算「纯配置」给发现阶段用，
/// 容器建好后再 <c>with</c> 上日志/上报/贡献表等运行期服务，不必写两份。
/// </summary>
public sealed record PluginHostOptions
{
    /// <summary>插件扫描根，按优先级从高到低排列。</summary>
    public required IReadOnlyList<string> PluginRoots { get; init; }

    /// <summary>插件专属数据根目录；每个插件使用其子目录。</summary>
    public required string DataRoot { get; init; }

    /// <summary>权限授予与禁用状态等宿主侧状态目录。</summary>
    public required string StateRoot { get; init; }

    public IPluginPermissionPrompt? PermissionPrompt { get; init; }

    public bool RequirePermissionConfirm { get; init; } = true;

    public bool Enabled { get; init; } = true;

    public Version HostVersion { get; init; } = new(1, 0, 0);

    public Version HostApiVersion { get; init; } = new(1, 0);

    public string RuntimeMoniker { get; init; } = "net10.0";

    public ILogger? Logger { get; init; }

    /// <summary>统一错误上报；为空时仅写日志（测试/CLI 可省略）。</summary>
    public IErrorReporter? Reporter { get; init; }

    public TimeSpan InitializeTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan FailureWindow { get; init; } = TimeSpan.FromMinutes(5);

    public int FailureThreshold { get; init; } = 3;

    /// <summary>进程插件白名单；插件显式调起的可执行文件必须在此登记，默认不允许。</summary>
    public IReadOnlyCollection<string> ProcessWhitelist { get; init; } = Array.Empty<string>();

    /// <summary>进程插件单条命令的超时；超时后取消并提示，不杀进程（下次命令可复用同一进程）。</summary>
    public TimeSpan ProcessCommandTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>插件签名信任公钥（PEM，RSA）。为空时带 signature 的清单会被拒绝。</summary>
    public string? SignaturePublicKey { get; init; }

    /// <summary>
    /// 可选的发现缓存：组合期建模块表与启动期加载共用，避免同一进程重复解析清单。
    /// 为空时每次扫描都重新读盘。
    /// </summary>
    public PluginDiscoveryCache? DiscoveryCache { get; init; }
    /// <summary>是否要求所有清单必须带签名；市场分发场景应开启。</summary>
    public bool RequireSignature { get; init; }

    /// <summary>剪贴板后端；由 UI 层注入，未注入时插件访问剪贴板会被拒绝。</summary>
    public IPluginClipboardBackend? Clipboard { get; init; }

    /// <summary>
    /// 贡献表；插件清单声明的命令/驱动会写进这张表，UI 只读它。
    /// 为空时宿主自建一个私有实例，保证这条路径在任何宿主里都被执行到。
    /// </summary>
    public IContributionRegistry? Contributions { get; init; }
}

/// <summary>剪贴板访问抽象；PluginHost 不引用 WPF，由组合根提供实现。</summary>
public interface IPluginClipboardBackend
{
    string? GetText();

    void SetText(string text);
}
