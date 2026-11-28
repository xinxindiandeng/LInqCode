using LinqCode.Abstractions.Ai;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.Modules;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Updates;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Schema;

namespace LinqCode.UI.Shell;

/// <summary>
/// Shell 的完整依赖表。按用途拆成 5 组，避免一个 41 属性的扁平类继续线性膨胀；
/// 组合根只负责填表，MainViewModel 不再逐个接收 20 多个参数。
/// 各组都遵循同一约定：`*` 必填项在组内声明为 required，可选端口允许为空。
/// </summary>
public sealed class ShellServices
{
    /// <summary>编译、执行、文件与本地化：缺任何一项窗口都无法工作。</summary>
    public required ShellCoreServices Core { get; init; }

    public ShellDataServices Data { get; init; } = new();

    public ShellWorkspaceServices Workspace { get; init; } = new();

    /// <summary>插件 / 模块 / 诊断：这三个是"可缺席"的扩展平面。</summary>
    public ShellExtensionServices Extensions { get; init; } = new();

    public ShellAiServices Ai { get; init; } = new();

    /// <summary>工具与运维：检查更新等可选端口，缺省时对应入口如实提示。</summary>
    public ShellToolServices Tools { get; init; } = new();
}

/// <summary>工具与运维端口。</summary>
public sealed class ShellToolServices
{
    public IUpdateService? UpdateService { get; init; }

    /// <summary>帮助 → 反馈：生成脱敏报告文本；为空时对话框如实提示不可用。</summary>
    public Func<string?, string>? FeedbackReport { get; init; }
}

/// <summary>内核基础服务；窗口没有这些就没法编译和打开文件。</summary>
public sealed class ShellCoreServices
{
    public required IQueryCompiler Compiler { get; init; }

    public required IQuerySessionFactory SessionFactory { get; init; }

    public required IQueryFileService FileService { get; init; }

    public required IFileDialogService Dialogs { get; init; }

    public required ILocalizer Localizer { get; init; }

    public required IErrorReporter Reporter { get; init; }

    public required ExecutionOptions ExecutionOptions { get; init; }

    public required string SamplesDirectory { get; init; }
}

/// <summary>连接与包还原：数据类功能，无连接时窗口仍可用（只是没有数据库）。</summary>
public sealed class ShellDataServices
{
    public IPackageRestorer? PackageRestorer { get; init; }

    public IConnectionRepository? ConnectionRepository { get; init; }

    public SchemaLoader? SchemaLoader { get; init; }

    public IReadOnlyList<ConnectionDriverOption>? ConnectionDrivers { get; init; }

    public Func<ConnectionInfo, string?, ConnectionTestResult>? ConnectionTester { get; init; }

    public Func<ConnectionInfo, CancellationToken, Task<QueryConnection>>? ResolveConnection { get; init; }

    public Action? InitializeSampleDatabase { get; init; }

    /// <summary>表数据维护端口；为空时数据库工具入口整体隐藏/禁用。</summary>
    public ITableDataService? TableData { get; init; }

    /// <summary>按路径新建 SQLite 库文件，返回实际路径。</summary>
    public Func<string, string>? CreateDatabaseFile { get; init; }
}

/// <summary>编辑状态：偏好、崩溃恢复、结果检视与调试会话。</summary>
public sealed class ShellWorkspaceServices
{
    public UiPreferences? Preferences { get; init; }

    public Action<UiPreferences>? SavePreferences { get; init; }

    public ISemanticService? SemanticService { get; init; }

    public IRecoveryService? RecoveryService { get; init; }

    public Func<string, string, bool>? ConfirmRecovery { get; init; }

    public IQueryInspectionService? InspectionService { get; init; }

    public IDebugSessionFactory? DebugSessionFactory { get; init; }
}

/// <summary>扩展平面：插件宿主、模块内核与诊断；任一为空都退回"只用容器服务"。</summary>
public sealed class ShellExtensionServices
{
    public IPluginManager? PluginManager { get; init; }

    /// <summary>命令/驱动贡献的唯一来源；插件宿主与内核模块共用同一实例。</summary>
    public IContributionRegistry? Contributions { get; init; }

    public IModuleManager? ModuleManager { get; init; }

    public IDiagnosticsQuery? DiagnosticsQuery { get; init; }

    public IDiagnosticsExporter? DiagnosticsExporter { get; init; }
}

/// <summary>
/// AI 端口：实现由组合根注册，UI 只认 Abstractions 契约。
/// 除工作区与脚本执行器外都用 Func 惰性取，保证启动期不构建 AI 依赖。
/// </summary>
public sealed class ShellAiServices
{
    public IScriptWorkspace? ScriptWorkspace { get; init; }

    public IAiScriptRunner? ScriptRunner { get; init; }

    public IAiSchemaAccessor? SchemaAccessor { get; init; }

    public IAiContextProvider? ContextProvider { get; init; }

    public IAiScriptLibrary? ScriptLibrary { get; init; }

    public Func<IAiAssistant?>? Assistant { get; init; }

    public Func<IAiEditApplier?>? Edits { get; init; }

    public Func<IAiSettingsService?>? Settings { get; init; }

    /// <summary>内联补全端口；为空时编辑器不响应补全快捷键。</summary>
    public Func<IAiInlineCompletion?>? InlineCompletion { get; init; }

    public Func<IAiSkillCatalog?>? Skills { get; init; }

    public Func<IAiMemoryStore?>? Memory { get; init; }

    /// <summary>M3 会话存储；为空时 AI 面板退回只存内存历史。</summary>
    public Func<IAiChatSessionStore?>? Sessions { get; init; }

    /// <summary>M4 MCP 运行时；为空时面板不显示 MCP 入口。</summary>
    public Func<IAiMcpService?>? Mcp { get; init; }

    /// <summary>M4 MCP 配置读写；与运行时分开注入，便于只编辑配置不加载模块。</summary>
    public Func<IAiMcpSettingsService?>? McpSettings { get; init; }
}

/// <summary>
/// 结果面板内嵌 AI 对话所需的最小端口集合。全部惰性取：只有真正点开 AI 页签时才构建。
/// 完整助手（会话侧栏、技能、记忆、MCP）仍由 <see cref="ShellAiServices"/> 上的窗口入口提供。
/// </summary>
public sealed class AiPanelServices
{
    public Func<IAiAssistant?> Assistant { get; init; } = static () => null;

    public Func<IAiEditApplier?> Edits { get; init; } = static () => null;

    public Func<IAiSettingsService?> Settings { get; init; } = static () => null;

    public Func<IAiChatSessionStore?> Sessions { get; init; } = static () => null;

    public IAiContextProvider? Context { get; init; }
}
