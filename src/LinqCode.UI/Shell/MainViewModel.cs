using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Abstractions.NuGet;
using LinqCode.Abstractions.Plugins;
using LinqCode.Abstractions.Results;
using LinqCode.Abstractions.Schema;
using LinqCode.Abstractions.Semantic;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Layout;
using LinqCode.Core.Queries;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;
using LinqCode.Core.Tools;
using LinqCode.Diagnostics.ErrorReporting;
using LinqCode.Localization;
using LinqCode.Platform.Abstractions;
using LinqCode.UI.Commands;
using LinqCode.UI.Debugging;
using LinqCode.UI.Dialogs;
using LinqCode.UI.Editor;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Schema;
using LinqCode.UI.Themes;

namespace LinqCode.UI.Shell;

public sealed partial class MainViewModel : ObservableObject, IQueryRunHost, IRecoveryHost, ITabDocumentHost, IConnectionHost, IDatabaseHost, IDebugHost, IPluginHost, IShellCommandHost, IExplorerHost, IReferenceHost, IHotReloadHost, IDisposable
{
    private readonly IQueryFileService _fileService;
    private readonly ILocalizer _localizer;
    private readonly IErrorReporter _reporter;
    private readonly Func<ConnectionInfo, CancellationToken, Task<QueryConnection>>? _resolveConnection;
    private readonly Func<string, string, bool>? _confirmRecovery;
    private readonly QueryRunCoordinator _run;
    private readonly RecoveryCoordinator _recovery;
    private readonly TabDocumentCoordinator _tabs;
    private readonly QueryFileCoordinator _files;
    private readonly ConnectionCoordinator _connections;
    private readonly ConnectionMaintenance _connectionMaintenance;
    private readonly DatabaseCoordinator _database;
    private readonly DebugRunCoordinator _debug;
    private readonly PluginCoordinator _plugins;
    private readonly DiagnosticsCoordinator _diagnostics;
    private readonly ShellCommandCoordinator _shell;
    private readonly ExternalToolLauncher _tools;
    private readonly ExplorerCoordinator _explorer;
    private readonly ReferenceResolver _references;
    private readonly IConnectionRepository? _connectionRepository;
    private readonly Action? _initializeSampleDatabase;
    private readonly IPackageRestorer? _packageRestorer;
    private readonly IUpdateService? _updateService;
    private readonly IDiagnosticsQuery? _diagnosticsQuery;

    private UiPreferences _preferences;
    private ConnectionInfo? _selectedConnection;
    private QueryTabViewModel? _selectedTab;
    private bool _isRunning;
    private bool _wordWrap;
    private readonly HotReloadCoordinator _hotReloadCoordinator;
    private readonly Action<UiPreferences>? _savePreferences;
    private bool _suppressPersist;
    private bool _hotReload = true;
    private bool _showResultsPanel = true;
    private bool _showLineNumbers = true;
    private int _tabSize = 4;
    private bool _useSpaces = true;
    private bool _isExplorerVisible = true;
    private bool _resultsToGrid;
    private bool _autoGenerateHeadings;
    private bool _showStatusBar = true;
    private bool _highlightCurrentLine = true;
    private bool _showWhitespace;
    private bool _indentGuides;
    private bool _autoCloseBrackets = true;
    private double _explorerWidth = 300;
    private double _editorFontSize = 13;
    private int _caretLine = 1;
    private int _caretColumn = 1;
    private string _statusText;
    private string _elapsedText = string.Empty;
    private string _lineColumnText = "Line: 1 Char: 1 Col: 1";

    public MainViewModel(ShellServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var compiler = services.Core.Compiler;
        var sessionFactory = services.Core.SessionFactory;
        var fileService = services.Core.FileService;
        var dialogs = services.Core.Dialogs;
        var localizer = services.Core.Localizer;
        var reporter = services.Core.Reporter;
        var executionOptions = services.Core.ExecutionOptions;
        var packageRestorer = services.Data.PackageRestorer;
        var samplesDirectory = services.Core.SamplesDirectory;
        var connectionRepository = services.Data.ConnectionRepository;
        var schemaLoader = services.Data.SchemaLoader;
        var connectionDrivers = services.Data.ConnectionDrivers;
        var connectionTester = services.Data.ConnectionTester;
        var resolveConnection = services.Data.ResolveConnection;
        var preferences = services.Workspace.Preferences;
        var savePreferences = services.Workspace.SavePreferences;
        var semanticService = services.Workspace.SemanticService;
        var recoveryService = services.Workspace.RecoveryService;
        var confirmRecovery = services.Workspace.ConfirmRecovery;
        var inspectionService = services.Workspace.InspectionService;
        var debugSessionFactory = services.Workspace.DebugSessionFactory;
        var pluginManager = services.Extensions.PluginManager;
        var initializeSampleDatabase = services.Data.InitializeSampleDatabase;

        _fileService = fileService;
        _localizer = localizer;
        _reporter = reporter;
        InitializeAi(services);
        _resolveConnection = resolveConnection;
        _preferences = preferences ?? UiPreferences.Default;
        _savePreferences = savePreferences;
        _showResultsPanel = _preferences.ShowResultsPanel;
        _isExplorerVisible = _preferences.ShowExplorer;
        _editorFontSize = _preferences.FontSize;
        _wordWrap = _preferences.WordWrap;
        _showLineNumbers = _preferences.ShowLineNumbers;
        _tabSize = _preferences.TabSize;
        _useSpaces = _preferences.UseSpaces;
        _hotReload = _preferences.HotReload;
        _resultsToGrid = _preferences.ResultsToGrid;
        _autoGenerateHeadings = _preferences.AutoGenerateHeadings;
        _showStatusBar = _preferences.ShowStatusBar;
        _highlightCurrentLine = _preferences.HighlightCurrentLine;
        _showWhitespace = _preferences.ShowWhitespace;
        _indentGuides = _preferences.IndentGuides;
        _autoCloseBrackets = _preferences.AutoCloseBrackets;
        // 引擎和界面进程可能不是同一个：进程隔离时由每次运行的 RPC 请求把这两个值带到宿主。
        ResultDisplayOptions.ToGrid = _resultsToGrid;
        ResultDisplayOptions.GenerateHeadings = _autoGenerateHeadings;
        SemanticService = semanticService;
        _confirmRecovery = confirmRecovery;
        var connectionServices = new ConnectionServices(
            connectionRepository,
            connectionDrivers ?? [],
            connectionTester,
            localizer,
            services.Data.TableData,
            services.Data.CreateDatabaseFile);
        _connections = new ConnectionCoordinator(this, connectionServices);
        _connectionMaintenance = new ConnectionMaintenance(this, connectionServices, id => _connections.Reload(id));
        _database = new DatabaseCoordinator(
            this,
            new DatabaseServices(services.Data.TableData, localizer));
        _references = new ReferenceResolver(this, new ReferenceServices(packageRestorer, localizer, reporter));
        _connectionRepository = connectionRepository;
        _initializeSampleDatabase = initializeSampleDatabase;
        _packageRestorer = packageRestorer;
        _updateService = services.Tools.UpdateService;
        _diagnosticsQuery = services.Extensions.DiagnosticsQuery;
        _explorer = new ExplorerCoordinator(this, new ExplorerServices(fileService, samplesDirectory, localizer));
        _debug = new DebugRunCoordinator(this, new DebugRunServices(compiler, localizer, reporter), _references);
        _plugins = new PluginCoordinator(this, new PluginServices(pluginManager, services.Extensions.Contributions, localizer, reporter));
        _diagnostics = new DiagnosticsCoordinator(new DiagnosticsServices(
            services.Extensions.ModuleManager,
            services.Extensions.DiagnosticsQuery,
            services.Extensions.DiagnosticsExporter,
            dialogs));
        _shell = new ShellCommandCoordinator(this, new ShellCommandServices(
            savePreferences,
            localizer,
            reporter,
            services.Tools.FeedbackReport,
            dialogs));
        _tools = new ExternalToolLauncher(this, new ToolLaunchServices(localizer, reporter));
        _tabs = new TabDocumentCoordinator(this, localizer, inspectionService);
        _files = new QueryFileCoordinator(
            _tabs,
            this,
            new TabDocumentServices(fileService, dialogs, localizer, reporter));
        _recovery = new RecoveryCoordinator(recoveryService, localizer, reporter, this, _preferences.AutoSaveSeconds);
        _run = new QueryRunCoordinator(
            new QueryRunServices(compiler, sessionFactory, executionOptions, localizer, reporter),
            _references,
            new RunConnectionResolver(this, new RunConnectionServices(resolveConnection, localizer, reporter)),
            this);
        _hotReloadCoordinator = new HotReloadCoordinator(this);

        SchemaLoader = schemaLoader;
        _statusText = localizer["Status.Ready"];

        Debugger = new DebuggerViewModel(localizer, debugSessionFactory);
        Debugger.StateChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsDebugging));
            StatusText = Debugger.StateText;
            RaiseCommandStates();
        };
        // 能力是在 initialize 响应回来之后才落定的，那一刻状态没变（早已停在暂停态），
        // 只能靠属性通知把「设置下一语句」的可用性刷新一次，否则它会一直灰到下一次状态切换。
        Debugger.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(DebuggerViewModel.CanSetNextStatement)
                or nameof(DebuggerViewModel.SupportsSetNextStatement))
            {
                (SetNextStatementCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        };

        WireCommands(localizer);

        Commands = new CommandRegistry(exception => _reporter.Report(exception, "Command"));
        RegisterCommands();

        _connections.Reload();
        _explorer.Refresh();
        NewQuery();

        // 设置里勾了「启动时检查更新」：只读清单、不下载；没配置更新源时 CheckAsync 直接报告不可用，静默即可。
        if (_updateService is not null && _preferences.CheckOnStart)
        {
            _ = CheckUpdatesOnStartAsync();
        }
    }

}

/// <summary>“文件 → 最近打开”菜单项：显示名 + 打开命令。</summary>
public sealed record RecentFileMenuItem(string Display, ICommand Command);
