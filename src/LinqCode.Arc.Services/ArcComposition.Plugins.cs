using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Updates;
using LinqCode.Abstractions.Ai;
using LinqCode.AI;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Debugger;
using LinqCode.Drivers.EFCore;
using LinqCode.Modularity;
using LinqCode.Platform.Abstractions;
using LinqCode.PluginHost;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Connections;
using LinqCode.Runtime.Execution;
using LinqCode.Runtime.Inspection;
using LinqCode.Runtime.NuGet;
using LinqCode.Runtime.QueryFiles;
using LinqCode.Runtime.Semantic;
using LinqCode.Runtime.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// PluginHost 与命名空间同名（LinqCode.PluginHost.PluginHost），显式定性别名，避免与命名空间混淆。
using PluginHostImpl = LinqCode.PluginHost.PluginHost;

namespace LinqCode.Arc.Services;

public static partial class ArcComposition
{
    // 插件接线：宿主能力（剪贴板等）的桥接与插件宿主选项。
    /// <summary>把服务层的小接口桥到插件宿主的剪贴板契约：只有这一个类知道两者的对应关系。</summary>
    private sealed class ClipboardBridge(Plugins.IArcClipboard inner) : IPluginClipboardBackend
    {
        public string? GetText() => inner.GetText();

        public void SetText(string text) => inner.SetText(text);
    }

    /// <summary>插件根：应用数据目录与程序目录各一个，与 WPF 版同构，便于同一个插件包两边都能用。</summary>
    private static PluginHostOptions CreatePluginOptions(IPlatformServices platform, ArcStartupOptions options)
    {
        var roaming = platform.Paths.RoamingAppData;
        var stateRoot = Path.Combine(roaming, "arc", "plugin-state");
        var dataRoot = Path.Combine(roaming, "arc", "plugin-data");
        Directory.CreateDirectory(stateRoot);
        Directory.CreateDirectory(dataRoot);

        return new PluginHostOptions
        {
            PluginRoots =
            [
                Path.Combine(roaming, "plugins"),
                Path.Combine(AppContext.BaseDirectory, "plugins"),
            ],
            DataRoot = dataRoot,
            StateRoot = stateRoot,
            Enabled = options.PluginsEnabled,
            // 权限一律走「需要确认」，征询入口由界面层注入；没注入时宿主按拒绝处理。
            RequirePermissionConfirm = true,
            PermissionPrompt = options.PermissionPrompt,
        };
    }
}
