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

/// <summary>
/// 启动参数：界面侧只允许通过这里改服务层的行为，不直接碰容器。
/// </summary>
public sealed record ArcStartupOptions
{
    /// <summary>
    /// 跨线程回写方式。界面模式传 Avalonia 的 Dispatcher；离屏验收没有消息循环，留空即同步执行。
    /// </summary>
    public Action<Action>? Post { get; init; }

    /// <summary>插件扫描开关。关掉后宿主仍存在，只是不加载任何插件。</summary>
    public bool PluginsEnabled { get; init; } = true;

    /// <summary>插件剪贴板后端；由界面层实现（Avalonia 的 Clipboard），不注入时插件访问剪贴板会被拒绝。</summary>
    public Plugins.IArcClipboard? Clipboard { get; init; }

    /// <summary>插件权限征询；界面层实现。为空时按宿主的默认策略（拒绝需确认的权限）。</summary>
    public IPluginPermissionPrompt? PermissionPrompt { get; init; }

    /// <summary>当前是否深色：结果格式化器要按主题产出 HTML 片段。</summary>
    public Func<bool>? IsDarkMode { get; init; }

    /// <summary>平台服务；为空时用本层的便携实现。</summary>
    public IPlatformServices? Platform { get; init; }

    /// <summary>编译缓存根目录；为空时用平台目录下的 <c>arc/compile-cache</c>。</summary>
    public string? CacheRoot { get; init; }

    /// <summary>是否进程隔离执行。<c>LinqCode.Host.exe</c> 还没随新前端发布，默认进程内。</summary>
    public bool UseProcessIsolation { get; init; }

    /// <summary>取消的软等待毫秒数；改动后需重启才生效。</summary>
    public int SoftCancelMs { get; init; } = 2000;

    /// <summary>取消的硬超时毫秒数；改动后需重启才生效。</summary>
    public int HardCancelMs { get; init; } = 5000;

    /// <summary>结果表格最多显示的行数；改动后需重启才生效。</summary>
    public int MaxRows { get; init; } = 10000;

    /// <summary>结果对象的最大嵌套深度；改动后需重启才生效。</summary>
    public int MaxDepth { get; init; } = 20;

    /// <summary>结果字符串的最大长度；改动后需重启才生效。</summary>
    public int MaxStringLength { get; init; } = 1_000_000;

    /// <summary>最近文件列表保留条数；改动后需重启。</summary>
    public int RecentLimit { get; init; } = 20;

    /// <summary>脚本工作目录（<c>#load</c> 相对路径的基准）。</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// 数据根目录。给了就把「本地 + 漫游」两类数据目录整体接管到该目录下
    /// （连接仓库、示例库、最近列表、设置、插件状态全跟着走）。
    /// </summary>
    /// <remarks>
    /// 离屏验收与冒烟必须传它：它们会建临时 SQLite 库并登记连接，
    /// 走真实漫游目录就会把 <c>lp-arc-shot-*</c> 这类一次性连接写进用户的仓库，
    /// 跑几次验收之后连接树里全是打不开的空库。
    /// </remarks>
    public string? DataRoot { get; init; }
}

/// <summary>
/// 新前端的服务层组合根：ui + 服务 + 插件 + 内核 的接线全在这里。
/// </summary>
/// <remarks>
/// 与 WPF 版的 <c>LinqCode.App/Composition/CompositionRoot</c> 是同一套实现的另一个入口，
/// 但刻意更薄：只装「写字、跑、看结果、插件命令、脚本列表」这几条链路。
/// 连接、NuGet、AI、调试器的装配留在 WPF 版，等新前端真接那块时再搬——
/// 提前搬过来只会让两个组合根各自长出一半，谁也不敢改。
/// <para>
/// 分层在这里是可见的：往下是内核（<see cref="LinqCode.Runtime"/> 编译执行 + <see cref="LinqCode.Modularity"/> 模块宿主）
/// 与插件（<see cref="LinqCode.PluginHost"/>）；往上只暴露本层的类型，界面不认识插件宿主。
/// </para>
/// </remarks>
public static class ArcComposition
{
    public static ServiceProvider Create(ArcStartupOptions? options = null)
    {
        options ??= new ArcStartupOptions();

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Warning));

        var platform = options.Platform
            ?? new Platform.ArcPlatformServices(options.IsDarkMode, options.DataRoot);
        platform.Paths.EnsureCreated();
        services.AddSingleton(platform);

        var cacheRoot = options.CacheRoot ?? platform.Paths.CompileCacheDirectory;
        services.AddSingleton(new ExecutionOptions
        {
            // 进程内会话：LinqCode.Host.exe 还没有随新前端一起发布，隔离执行留到发布环节再接。
            UseProcessIsolation = options.UseProcessIsolation,
            SoftCancelMs = options.SoftCancelMs,
            HardCancelMs = options.HardCancelMs,
            WorkingDirectory = options.WorkingDirectory ?? Environment.CurrentDirectory,
            CompileCacheRoot = cacheRoot,
        });

        services.AddSingleton<IQueryCompiler>(sp => new RoslynQueryCompiler(
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<RoslynQueryCompiler>(),
            cacheRoot));

        // 连接工厂：SQL 与挂了连接的 C# 脚本都经它打开真实数据库。
        var connectionFactory = EfCoreDrivers.CreateConnectionFactory();
        services.AddSingleton(connectionFactory);

        services.AddSingleton<IQuerySessionFactory>(sp => new QuerySessionFactory(
            sp.GetRequiredService<ILoggerFactory>(),
            new FormatOptions
            {
                IsDarkTheme = options.IsDarkMode?.Invoke() ?? false,
                MaxDepth = options.MaxDepth,
                MaxRows = options.MaxRows,
                MaxStringLength = options.MaxStringLength,
            },
            connectionFactory));

        // 检查页签的数据来源：IL / 语法树 / 表达式树都在 LinqCode.Runtime 里，界面不直接碰 Roslyn。
        // 原生反汇编要经 LinqCode.Host.exe --inspect；新前端还没随宿主发布，拿不到时页面上会写明原因。
        services.AddSingleton<IQueryInspectionService>(_ => new QueryInspectionService());

        // 脚本文件读写与最近列表：路径放在 Arc 的漫游目录下，不碰 WPF 版的 recent-files.json。
        services.AddSingleton<IQueryFileService>(_ => new QueryFileService(
            Path.Combine(platform.Paths.RoamingAppData, "arc", "recent-files.json"),
            options.RecentLimit));

        // 调试：netcoredbg 的定位与会话都在 LinqCode.Debugger 里，界面只经 IDebugSessionFactory 契约使用。
        services.AddSingleton<IDebugSessionFactory>(_ => new DapDebugSessionFactory());

        // 连接仓库与内置示例库：连接文件放在 Arc 自己的漫游目录，不碰 WPF 版。
        // 密码存储用平台层的便携实现；密钥库不可用时仓库会拒绝明文（SQLite 不需要密码）。
        services.AddSingleton(sp => new ConnectionRepository(
            Path.Combine(platform.Paths.RoamingAppData, "arc", "connections.json"),
            platform.Passwords));
        services.AddSingleton(sp => new ArcConnectionService(
            sp.GetRequiredService<ConnectionRepository>(),
            platform.Passwords,
            Path.Combine(platform.Paths.RoamingAppData, "arc", "samples")));
        services.AddSingleton(sp => new ArcSchemaService(
            sp.GetRequiredService<ArcConnectionService>()));

        // 检查更新：配置来自程序目录旁的 updates.json；只填 githubRepo 时取该仓库最新 Release 的签名清单。
        services.AddSingleton<IUpdateService>(_ =>
        {
            var options = UpdateOptions.Load(AppContext.BaseDirectory, out var configError, frontend: "arc");
            return new UpdateClient(options, configError: configError);
        });

        // 表数据编辑：界面只认 ITableDataService，SQLite 实现留在驱动层。
        services.AddSingleton(_ => EfCoreDrivers.CreateTableDataService());

        // NuGet 引用：缓存放在 Arc 自己的漫游目录，不碰 WPF 版的缓存。
        // 还原器命中缓存时不联网，所以每次运行前调用它也不会拖慢「跑一下」。
        services.AddSingleton(_ => new NuGetCache(
            Path.Combine(platform.Paths.RoamingAppData, "arc", "nuget")));
        services.AddSingleton<IPackageRestorer>(sp => new NuGetRestorer(
            sp.GetRequiredService<NuGetCache>()));

        // 语义：诊断、补全、转到定义、重命名、格式化全在 LinqCode.Runtime，界面只经契约使用。
        services.AddSingleton<ISemanticService>(_ => new RoslynSemanticService());

        // 指令目录是只读内置 JSON，启动时不需要预热；窗口打开时按需检索。
        services.AddSingleton<Instructions.ArcInstructionService>();

        // AI：密钥只进会话内存（关闭即失效），settings.json 里永远只有引用。
        var post = options.Post ?? (action => action());
        services.AddSingleton<ISecretStore>(new ArcSessionSecretStore());
        services.AddSingleton<IScriptWorkspace>(sp => new ArcScriptWorkspace(
            () => sp.GetRequiredService<Documents.ArcDocumentHost>().ActiveDocument,
            post));
        services.AddSingleton(new ArcApprovalPrompt());
        services.AddSingleton<IAiApprovalPrompt>(sp => sp.GetRequiredService<ArcApprovalPrompt>());
        services.AddLpAi(new AiModuleOptions
        {
            DataRoot = Path.Combine(platform.Paths.RoamingAppData, "arc", "ai"),
        });
        services.AddSingleton<IAiContextProvider>(sp => new ArcAiContextProvider(
            () => sp.GetRequiredService<Documents.ArcDocumentHost>().ActiveDocument));
        services.AddSingleton<IAiScriptRunner>(sp => new ArcAiScriptRunner(
            () => sp.GetRequiredService<Documents.ArcDocumentHost>().ActiveDocument,
            post));
        services.AddSingleton<IAiScriptLibrary>(sp =>
        {
            var host = () => sp.GetRequiredService<Documents.ArcDocumentHost>();
            var explorer = () => sp.GetRequiredService<Explorer.ArcExplorerService>();
            return new ArcScriptLibrary(
                () => host().Documents,
                () => host().ActiveDocument,
                () => explorer().Samples);
        });
        services.AddSingleton<IAiSchemaAccessor>(sp => new ArcAiSchemaAccessor(
            () => sp.GetRequiredService<Documents.ArcDocumentHost>().ActiveDocument,
            sp.GetRequiredService<ArcConnectionService>(),
            sp.GetRequiredService<ArcSchemaService>()));
        services.AddSingleton(sp => new ArcAiAssistantService(
            sp.GetRequiredService<IAiAssistant>(),
            sp.GetRequiredService<IAiSettingsService>(),
            sp.GetRequiredService<IAiEditApplier>(),
            post,
            sp.GetRequiredService<ArcApprovalPrompt>()));

        services.AddSingleton(sp => new Documents.ArcDocumentHost(
            sp.GetRequiredService<IQueryCompiler>(),
            sp.GetRequiredService<IQuerySessionFactory>(),
            sp.GetRequiredService<ExecutionOptions>(),
            options.Post,
            sp.GetRequiredService<IQueryInspectionService>(),
            sp.GetRequiredService<IQueryFileService>(),
            sp.GetRequiredService<IDebugSessionFactory>(),
            sp.GetRequiredService<ArcConnectionService>(),
            sp.GetRequiredService<ArcAiAssistantService>(),
            sp.GetRequiredService<IPackageRestorer>(),
            sp.GetRequiredService<ISemanticService>(),
            sp.GetRequiredService<IAiInlineCompletion>()));

        services.AddSingleton(sp => new Explorer.ArcExplorerService(
            sp.GetRequiredService<IPlatformServices>().Paths,
            Path.Combine(AppContext.BaseDirectory, "samples")));

        var pluginOptions = CreatePluginOptions(platform, options);
        var pluginModules = services.AddPluginModuleLoading(pluginOptions, reservedModuleIds: []);
        services.AddSingleton(sp => new PluginHostImpl(pluginOptions with
        {
            Logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Plugins"),
            // 与内核共用同一张贡献表：界面读它，插件往里写，中间不再有第二条通路。
            Contributions = sp.GetRequiredService<IContributionRegistry>(),
            // 界面给的 IArcClipboard 在这里桥接到插件宿主的后端契约上。
            Clipboard = options.Clipboard is { } clipboard ? new ClipboardBridge(clipboard) : null,
            PermissionPrompt = options.PermissionPrompt ?? pluginOptions.PermissionPrompt,
        }));
        services.AddSingleton<IPluginManager>(sp => sp.GetRequiredService<PluginHostImpl>());

        // 内核：模块表照建（Arc 暂时没有内置模块），插件描述符先以只读发现的方式进表，
        // 与 WPF 版同一套语义——否则「插件是不是模块」在两个前端会有两个答案。
        services.AddLpModules(
            Array.Empty<ModuleRegistration>(),
            new ModuleOptions
            {
                StateRoot = Path.Combine(platform.Paths.RoamingAppData, "arc", "module-state"),
                Runtime = ModuleRuntimeSwitch.FromEnvironment(),
            },
            pluginModules.Descriptors);

        services.AddSingleton(sp => new Plugins.ArcPluginService(
            sp.GetRequiredService<IPluginManager>(),
            options.Post));

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
        });
    }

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
            // 新前端没有配置界面，权限一律走「需要确认」的保守默认，等接了审批对话框再放开。
            RequirePermissionConfirm = true,
        };
    }
}
