using System.Data.Common;
using System.IO;
using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Semantic;
using LinqCode.Debugger;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Drivers.EFCore;
using LinqCode.Drivers.EFCore.Database;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.Runtime.Compilation;
using LinqCode.Runtime.Connections;
using LinqCode.Runtime.Execution;
using LinqCode.Runtime.Inspection;
using LinqCode.Runtime.QueryFiles;
using LinqCode.Runtime.Semantic;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Schema;
using LinqCode.UI.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.App.Composition;

/// <summary>把容器里的服务映射成 MainViewModel 唯一的 ShellServices 依赖表。</summary>
internal static class ShellServicesFactory
{
    public static ShellServices Create(IServiceProvider services)
    {
        var paths = services.GetRequiredService<IAppPaths>();
        var platform = services.GetRequiredService<IPlatformServices>();
        var settings = services.GetRequiredService<AppSettingsSession>();
        var connections = services.GetRequiredService<ConnectionRepository>();

        return new ShellServices
        {
            Core = new ShellCoreServices
            {
                Compiler = services.GetRequiredService<IQueryCompiler>(),
                SessionFactory = services.GetRequiredService<IQuerySessionFactory>(),
                FileService = services.GetRequiredService<IQueryFileService>(),
                Dialogs = platform.FileDialogs,
                Localizer = services.GetRequiredService<ILocalizer>(),
                Reporter = services.GetRequiredService<IErrorReporter>(),
                ExecutionOptions = services.GetRequiredService<ExecutionOptions>(),
                SamplesDirectory = Path.Combine(AppContext.BaseDirectory, "samples"),
            },
            Data = new ShellDataServices
            {
                PackageRestorer = services.GetRequiredService<IPackageRestorer>(),
                ConnectionRepository = connections,
                SchemaLoader = services.GetRequiredService<SchemaLoader>(),
                ConnectionDrivers = services.GetRequiredService<IReadOnlyList<ConnectionDriverOption>>(),
                ConnectionTester = TestConnection,
                ResolveConnection = (connection, cancellationToken) => ConnectionResolver.ResolveAsync(
                    connection,
                    platform.Passwords,
                    cancellationToken),
                InitializeSampleDatabase = () => EnsureSampleConnection(connections, paths.RoamingAppData),
                TableData = EfCoreDrivers.CreateTableDataService(),
                CreateDatabaseFile = SqliteDatabase.Create,
            },
            Workspace = new ShellWorkspaceServices
            {
                Preferences = settings.CreatePreferences(),
                SavePreferences = settings.SavePreferences,
                SemanticService = services.GetRequiredService<ISemanticService>(),
                RecoveryService = services.GetRequiredService<IRecoveryService>(),
                InspectionService = services.GetRequiredService<IQueryInspectionService>(),
                DebugSessionFactory = services.GetRequiredService<IDebugSessionFactory>(),
            },
            Extensions = new ShellExtensionServices
            {
                PluginManager = services.GetRequiredService<IPluginManager>(),
                Contributions = services.GetService<IContributionRegistry>(),
                ModuleManager = services.GetRequiredService<IModuleManager>(),
                DiagnosticsQuery = services.GetService<IDiagnosticsQuery>(),
                DiagnosticsExporter = services.GetService<IDiagnosticsExporter>(),
            },
            Tools = new ShellToolServices
            {
                // 更新源来自程序目录旁的 updates.json；缺失时 CheckAsync 会如实报告未配置。
                UpdateService = new LinqCode.Runtime.Updates.UpdateClient(
                    LinqCode.Runtime.Updates.UpdateOptions.Load(AppContext.BaseDirectory, out var updateConfigError),
                    configError: updateConfigError),
                // 反馈报告在 Runtime 侧统一脱敏（与日志、转储同一条管道）。
                FeedbackReport = description => LinqCode.Runtime.Help.FeedbackReportBuilder.Build(description, "WPF"),
            },
            Ai = new ShellAiServices
            {
                ScriptWorkspace = services.GetRequiredService<IScriptWorkspace>(),
                ScriptRunner = services.GetRequiredService<IAiScriptRunner>(),
                SchemaAccessor = services.GetRequiredService<IAiSchemaAccessor>(),
                ContextProvider = services.GetRequiredService<IAiContextProvider>(),
                ScriptLibrary = services.GetRequiredService<IAiScriptLibrary>(),
                Assistant = () => services.GetService<IAiAssistant>(),
                Edits = () => services.GetService<IAiEditApplier>(),
                Settings = () => services.GetService<IAiSettingsService>(),
                InlineCompletion = () => services.GetService<IAiInlineCompletion>(),
                Skills = () => services.GetService<IAiSkillCatalog>(),
                Memory = () => services.GetService<IAiMemoryStore>(),
                Sessions = () => services.GetService<IAiChatSessionStore>(),
                Mcp = () => services.GetService<IAiMcpService>(),
                McpSettings = () => services.GetService<IAiMcpSettingsService>(),
            },
        };
    }

    public static void EnsureSampleConnection(ConnectionRepository connections, string roamingAppData)
    {
        // 连接已存在时库文件仍可能被删掉：每次都先补库，再决定是否需要登记连接。
        var path = SampleDatabase.EnsureCreated(Path.Combine(roamingAppData, "samples"));
        if (connections.Connections.Any(connection =>
                string.Equals(connection.Name, SampleDatabase.ConnectionName, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        connections.SaveAsync(new ConnectionInfo
        {
            Name = SampleDatabase.ConnectionName,
            DriverId = SqliteDriver.Id,
            ConnectionString = $"Data Source={path}",
        }).GetAwaiter().GetResult();
    }

    private static ConnectionTestResult TestConnection(ConnectionInfo connection, string? password)
    {
        if (EfCoreDrivers.Find(connection.DriverId) is not EfCoreDriverBase driver)
        {
            return new ConnectionTestResult(false, "Unknown driver: " + connection.DriverId);
        }

        var probe = connection.Clone();
        if (!string.IsNullOrEmpty(password))
        {
            probe.ConnectionString = WithPassword(probe.ConnectionString, password);
        }

        var result = driver.TestConnectionDetailed(probe);
        return new ConnectionTestResult(result.Success, result.Error);
    }

    private static string WithPassword(string? connectionString, string password)
    {
        var builder = new DbConnectionStringBuilder();
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            builder.ConnectionString = connectionString;
        }

        builder["Password"] = password;
        return builder.ConnectionString;
    }
}
