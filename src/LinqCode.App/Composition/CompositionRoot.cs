using System.IO;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Semantic;
using LinqCode.App.Reporting;
using LinqCode.Debugger;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Drivers.EFCore;
using LinqCode.Localization;
using LinqCode.Modularity;
using LinqCode.Platform.Abstractions;
using LinqCode.PluginHost;
using LinqCode.PluginHost.Discovery;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Connections;
using LinqCode.Runtime.Execution;
using LinqCode.Runtime.Inspection;
using LinqCode.Runtime.NuGet;
using LinqCode.Runtime.QueryFiles;
using LinqCode.Runtime.Semantic;
using LinqCode.Runtime.Settings;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Schema;
using LinqCode.UI.Shell;
using LinqCode.UI.Themes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PluginHostImpl = LinqCode.PluginHost.PluginHost;

namespace LinqCode.App.Composition;

/// <summary>应用组合根：在这里能看到全部具体实现，UI 和模块只面向契约。</summary>
public static class CompositionRoot
{
    public static AppComposition Build(CompositionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var services = new ServiceCollection();
        services.AddSingleton(request.Paths);
        services.AddSingleton(request.SettingsStore);
        services.AddSingleton(request.Localizer);
        services.AddSingleton(request.LoggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(request.Reporter);
        if (request.Reporter is IDiagnosticsQuery diagnosticsQuery)
        {
            services.AddSingleton(diagnosticsQuery);
            services.AddSingleton<IDiagnosticsExporter>(sp => new DiagnosticsExporter(
                diagnosticsQuery,
                sp.GetRequiredService<IAppPaths>().LogDirectory,
                () => sp.GetRequiredService<IModuleManager>().Modules,
                sp.GetRequiredService<ILoggerFactory>().CreateLogger<DiagnosticsExporter>()));
        }
        services.AddSingleton(request.Platform);

        var settings = new AppSettingsSession(request.SettingsStore, request.Settings, request.Theme);
        services.AddSingleton(settings);

        services.AddSingleton(sp =>
        {
            var paths = sp.GetRequiredService<IAppPaths>();
            var current = sp.GetRequiredService<AppSettingsSession>().Current;
            return new ExecutionOptions
            {
                UseProcessIsolation = current.Execution.ProcessIsolation,
                SoftCancelMs = current.Execution.SoftCancelMs,
                HardCancelMs = current.Execution.HardCancelMs,
                HostPath = Path.Combine(AppContext.BaseDirectory, "LinqCode.Host.exe"),
                WorkingDirectory = Environment.CurrentDirectory,
                CompileCacheRoot = paths.CompileCacheDirectory,
            };
        });

        services.AddSingleton(sp =>
        {
            var paths = sp.GetRequiredService<IAppPaths>();
            // 读 NuGet.config 的 packageSources：镜像源只写在配置里，不读等于让用户配了看不见的效果。
            return NuGetRestorer.FromConfig(
                new NuGetCache(Path.Combine(paths.LocalAppData, "nuget")),
                logger: sp.GetRequiredService<ILoggerFactory>().CreateLogger<NuGetRestorer>());
        });
        services.AddSingleton<IPackageRestorer>(sp => sp.GetRequiredService<NuGetRestorer>());

        services.AddSingleton(sp =>
        {
            var paths = sp.GetRequiredService<IAppPaths>();
            var platform = sp.GetRequiredService<IPlatformServices>();
            // 只构造，不读盘：连接仓库与示例库由首帧后的 InitializeConnectionsAsync 装载。
            return new ConnectionRepository(
                Path.Combine(paths.RoamingAppData, "connections.json"),
                platform.Passwords);
        });
        services.AddSingleton<IConnectionRepository>(sp => sp.GetRequiredService<ConnectionRepository>());

        services.AddSingleton<IQueryConnectionFactory>(sp => new ReportingConnectionFactory(
            EfCoreDrivers.CreateConnectionFactory(),
            sp.GetRequiredService<IErrorReporter>()));
        services.AddSingleton(sp =>
        {
            var providers = EfCoreDrivers.CreateSchemaProviders()
                .ToDictionary(provider => provider.DriverId, StringComparer.OrdinalIgnoreCase);
            return new SchemaLoader(
                driverId => providers.TryGetValue(driverId, out var provider) ? provider : null);
        });
        services.AddSingleton<IReadOnlyList<ConnectionDriverOption>>(_ => EfCoreDrivers.CreateAll()
            .OfType<EfCoreDriverBase>()
            .Select(driver => new ConnectionDriverOption(driver.DriverId, driver.Name))
            .ToArray());

        services.AddSingleton<IQuerySessionFactory>(sp =>
        {
            var current = sp.GetRequiredService<AppSettingsSession>().Current;
            return new QuerySessionFactory(
                sp.GetRequiredService<ILoggerFactory>(),
                request.ResultsFormat ?? new FormatOptions
                {
                    IsDarkTheme = ThemeManager.IsDark,
                    MaxDepth = current.Results.MaxDepth,
                    MaxStringLength = current.Results.MaxStringLength,
                    MaxRows = current.Results.MaxRows,
                    // 结果区按 HTML / Grid 渲染：对象 Dump 的纯文本与 SQL 结果集的 HTML 都是白算的。
                    EmitPlainText = false,
                    EmitGridHtml = false,
                },
                sp.GetRequiredService<IQueryConnectionFactory>(),
                sp.GetRequiredService<IErrorReporter>());
        });
        services.AddSingleton<IQueryCompiler>(sp => new RoslynQueryCompiler(
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<RoslynQueryCompiler>(),
            sp.GetRequiredService<IAppPaths>().CompileCacheDirectory));
        services.AddSingleton<IQueryFileService>(sp => new QueryFileService(
            Path.Combine(sp.GetRequiredService<IAppPaths>().RoamingAppData, "recent.json"),
            sp.GetRequiredService<AppSettingsSession>().Current.Files.RecentLimit));
        services.AddSingleton<ISemanticService, RoslynSemanticService>();
        services.AddSingleton<IRecoveryService>(sp =>
            new RecoveryService(sp.GetRequiredService<IAppPaths>().RecoveryDirectory));
        services.AddSingleton<IQueryInspectionService, QueryInspectionService>();
        services.AddSingleton<IDebugSessionFactory, DapDebugSessionFactory>();

        // 组合期建模块表与启动期加载共用同一份清单发现缓存。
        var discoveryCache = new PluginDiscoveryCache();
        services.AddSingleton(sp => CreatePluginHost(sp, request, discoveryCache));
        services.AddSingleton<IPluginManager>(sp => sp.GetRequiredService<PluginHostImpl>());
        // AI 端口先于模块注册：模块自带的 TryAdd 默认实现不会覆盖宿主适配器。
        services.AddSingleton<ISecretStore>(request.Platform.Passwords);
        var aiWorkspace = new ShellScriptWorkspace();
        var aiRunner = new ShellScriptRunner();
        services.AddSingleton(aiWorkspace);
        services.AddSingleton<IScriptWorkspace>(aiWorkspace);
        services.AddSingleton(aiRunner);
        services.AddSingleton<IAiScriptRunner>(aiRunner);
        services.AddSingleton(sp => new ShellAiSchemaAccessor(sp.GetRequiredService<SchemaLoader>()));
        services.AddSingleton<IAiSchemaAccessor>(sp => sp.GetRequiredService<ShellAiSchemaAccessor>());
        var aiContext = new ShellAiContextProvider(aiWorkspace);
        services.AddSingleton(aiContext);
        services.AddSingleton<IAiContextProvider>(aiContext);
        var aiLibrary = new ShellAiScriptLibrary();
        services.AddSingleton(aiLibrary);
        services.AddSingleton<IAiScriptLibrary>(aiLibrary);
        services.AddSingleton<IAiApprovalPrompt, WpfAiApprovalPrompt>();

        // 插件是不是模块：组合期先做一次只读发现（只解析清单，不加载程序集），
        // 把插件描述符交给内核，否则模块表里永远看不到插件。
        var pluginOptions = CreatePluginHostOptions(request, discoveryCache);
        var pluginModules = services.AddPluginModuleLoading(
            pluginOptions,
            request.Modules.Select(module => module.Descriptor.Id));
        foreach (var skipped in pluginModules.Skipped)
        {
            request.LoggerFactory
                .CreateLogger("Plugins")
                .LogWarning("插件未进入模块表：{PluginId} {Reason}", skipped.Id, skipped.Reason);
        }

        services.AddLpModules(
            request.Modules,
            new ModuleOptions
            {
                StateRoot = Path.Combine(request.Paths.RoamingAppData, "plugin-state"),
                Runtime = ModuleRuntimeSwitch.FromEnvironment(),
            },
            pluginModules.Descriptors);

        services.AddSingleton(sp => new MainViewModel(ShellServicesFactory.Create(sp)));
        services.AddSingleton<MainWindow>();

        var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
        return new AppComposition(provider, settings);
    }

    /// <summary>
    /// 宿主配置拆两段：纯配置在组合期就要算出来（发现阶段要用它扫目录），
    /// 日志/上报/贡献表只能等容器建好后再 <c>with</c> 进去。
    /// </summary>
    private static PluginHostOptions CreatePluginHostOptions(
        CompositionRequest request,
        PluginDiscoveryCache discoveryCache)
    {
        var roaming = request.Paths.RoamingAppData;
        var stateRoot = Path.Combine(roaming, "plugin-state");
        var dataRoot = Path.Combine(roaming, "plugin-data");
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
            PermissionPrompt = new PluginPermissionPrompt(),
            RequirePermissionConfirm = request.Settings.Plugins.RequirePermissionConfirm,
            Enabled = request.Settings.Plugins.Enabled,
            SignaturePublicKey = LoadPluginSignatureKey(roaming),
            DiscoveryCache = discoveryCache,
        };
    }

    private static PluginHostImpl CreatePluginHost(
        IServiceProvider services,
        CompositionRequest request,
        PluginDiscoveryCache discoveryCache)
    {
        var options = CreatePluginHostOptions(request, discoveryCache) with
        {
            Logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Plugins"),
            Reporter = services.GetRequiredService<IErrorReporter>(),
            Clipboard = new WpfPluginClipboard(),
            // 与内核共用同一张贡献表：UI 读它，插件往里写，中间不再有第二条通路。
            Contributions = services.GetRequiredService<IContributionRegistry>(),
        };
        return new PluginHostImpl(options);
    }

    /// <summary>可选信任锚：用户把插件发布者公钥放到应用数据目录后，带签名的清单才会被验证。</summary>
    private static string? LoadPluginSignatureKey(string roamingAppData)
    {
        var path = Path.Combine(roamingAppData, "plugin-signing-key.pem");
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
