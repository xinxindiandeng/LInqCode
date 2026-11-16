using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Lp.Abstractions.Connections;
using Lp.Abstractions.Debugging;
using Lp.Abstractions.Execution;
using Lp.Abstractions.Inspection;
using Lp.Abstractions.NuGet;
using Lp.Abstractions.Plugins;
using Lp.Abstractions.Results;
using Lp.Abstractions.Schema;
using Lp.Abstractions.Semantic;
using Lp.Core.Queries;
using Lp.Diagnostics.ErrorReporting;
using Lp.Localization;
using Lp.Platform.Abstractions;
using Lp.UI.Commands;
using Lp.UI.Debugging;
using Lp.UI.Dialogs;
using Lp.UI.Editor;
using Lp.UI.Mvvm;
using Lp.UI.Schema;
using Lp.UI.Themes;

namespace Lp.UI.Shell;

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

    private UiPreferences _preferences;
    private ConnectionInfo? _selectedConnection;
    private QueryTabViewModel? _selectedTab;
    private bool _isRunning;
    private bool _wordWrap;
    private readonly HotReloadCoordinator _hotReloadCoordinator;
    private bool _hotReload = true;
    private bool _showResultsPanel = true;
    private bool _isExplorerVisible = true;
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
        _showResultsPanel = _preferences.ShowResultsPanel;
        SemanticService = semanticService;
        _confirmRecovery = confirmRecovery;
        _connections = new ConnectionCoordinator(
            this,
            new ConnectionServices(
                connectionRepository,
                connectionDrivers ?? [],
                connectionTester,
                localizer,
                services.Data.TableData,
                services.Data.CreateDatabaseFile));
        _database = new DatabaseCoordinator(
            this,
            new DatabaseServices(services.Data.TableData, localizer));
        _references = new ReferenceResolver(this, new ReferenceServices(packageRestorer, localizer, reporter));
        _connectionRepository = connectionRepository;
        _initializeSampleDatabase = initializeSampleDatabase;
        _packageRestorer = packageRestorer;
        _explorer = new ExplorerCoordinator(this, new ExplorerServices(fileService, samplesDirectory, localizer));
        _debug = new DebugRunCoordinator(this, new DebugRunServices(compiler, localizer, reporter), _references);
        _plugins = new PluginCoordinator(this, new PluginServices(pluginManager, services.Extensions.Contributions, localizer, reporter));
        _diagnostics = new DiagnosticsCoordinator(new DiagnosticsServices(
            services.Extensions.ModuleManager,
            services.Extensions.DiagnosticsQuery,
            services.Extensions.DiagnosticsExporter,
            dialogs));
        _shell = new ShellCommandCoordinator(this, new ShellCommandServices(savePreferences, localizer, reporter));
        _tools = new ExternalToolLauncher(this, new ToolLaunchServices(localizer, reporter));
        _tabs = new TabDocumentCoordinator(this, localizer, inspectionService);
        _files = new QueryFileCoordinator(
            _tabs,
            this,
            new TabDocumentServices(fileService, dialogs, localizer, reporter));
        _recovery = new RecoveryCoordinator(recoveryService, localizer, reporter, this);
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

        NewQueryCommand = new RelayCommand(NewQuery);
        OpenQueryCommand = new AsyncRelayCommand(_files.OpenViaDialogAsync);
        SaveQueryCommand = new AsyncRelayCommand(_files.SaveAsync);
        SaveAsQueryCommand = new AsyncRelayCommand(_files.SaveAsAsync);
        RunCommand = new AsyncRelayCommand(
            RunOrContinueAsync,
            () => SelectedTab is not null && !IsRunning && (!Debugger.IsActive || Debugger.CanContinue));
        StartDebugCommand = new AsyncRelayCommand(
            _debug.StartAsync,
            () => SelectedTab is not null && !IsRunning && !Debugger.IsActive && Debugger.IsAvailable);
        CancelCommand = new AsyncRelayCommand(_run.CancelAsync, () => IsRunning);
        ExitCommand = new RelayCommand(() => Application.Current.Shutdown());
        AboutCommand = new RelayCommand(_shell.ShowAbout);
        OptionsCommand = new RelayCommand(_shell.ShowOptions);
        AddConnectionCommand = new RelayCommand(_connections.Add, () => _connections.CanAdd);
        CreateDatabaseCommand = new AsyncRelayCommand(
            _connections.CreateDatabaseAsync,
            () => _connections.CanCreateDatabase);
        OpenDatabaseCommand = new AsyncRelayCommand(
            _connections.OpenDatabaseAsync,
            () => _connections.CanOpenDatabase);
        InitializeSampleDatabaseCommand = new RelayCommand(
            InitializeSampleDatabase,
            () => _initializeSampleDatabase is not null);
        NuGetManagerCommand = new RelayCommand(ShowNuGetManager, () => _packageRestorer is not null);
        EditConnectionCommand = new RelayCommand(_connections.Edit, () => _connections.CanEdit);
        DeleteConnectionCommand = new AsyncRelayCommand(_connections.DeleteAsync, () => _connections.CanEdit);
        RefreshSchemaCommand = new RelayCommand(() => SchemaRefreshRequested?.Invoke(this, EventArgs.Empty));
        CloseTabCommand = new RelayCommand<QueryTabViewModel>(_tabs.Close);
        NavigateBackCommand = new RelayCommand(_tabs.NavigateBack, () => _tabs.CanNavigateBack);
        NavigateForwardCommand = new RelayCommand(_tabs.NavigateForward, () => _tabs.CanNavigateForward);
        ToggleThemeCommand = new RelayCommand(_shell.ToggleTheme);
        ToggleResultsPanelCommand = new RelayCommand(_shell.ToggleResultsPanel);
        ShowMyScriptsCommand = new RelayCommand(_shell.ShowMyScripts);
        ShowSamplesCommand = new RelayCommand(_shell.ShowSamplesMenu);
        OpenScriptsFolderCommand = new RelayCommand(_files.OpenScriptsFolder);
        PluginManagerCommand = new RelayCommand(_plugins.ShowManagerDialog, () => _plugins.IsAvailable);
        DiagnosticsCommand = new AsyncRelayCommand(
            _diagnostics.OpenAsync,
            () => _diagnostics.IsAvailable,
            exception => _reporter.Report(exception, new ErrorContext
            {
                Source = ErrorSource.Application,
                ComponentId = "DiagnosticsCommand",
                Operation = "Open",
            }));

        // 独立工具统一走同一份目录：工具栏二级菜单与菜单命令共用启动器，新增助手只需登记目录项。
        var toolCommands = ExternalToolCatalog.All.ToDictionary(
            tool => tool.Id,
            tool => new RelayCommand(() => _tools.Launch(tool)));
        InstructionAssistantCommand = toolCommands[ExternalToolCatalog.InstructionAssistantId];
        AiAssistantCommand = new AsyncRelayCommand(
            OpenAiAssistantAsync,
            null,
            exception => _reporter.Report(exception, new ErrorContext
            {
                Source = ErrorSource.Application,
                ComponentId = "AiAssistant",
                Operation = "Open",
            }));
        ToolMenuItems = ExternalToolCatalog.All
            .Select(tool => new ToolMenuItem(localizer[tool.TitleKey], toolCommands[tool.Id]))
            .ToArray();

        // 菜单栏补齐后新增的命令：文件、编辑、视图、脚本、帮助各一组，均复用已有服务/标签页方法。
        NewQuerySamePropertiesCommand = new RelayCommand(_tabs.NewSameProperties);
        CloseAllTabsCommand = new RelayCommand(_tabs.CloseAll);
        CloseUnmodifiedTabsCommand = new RelayCommand(_tabs.CloseUnmodified, () => Tabs.Count > 0);
        SaveAllCommand = new AsyncRelayCommand(_files.SaveAllAsync, () => Tabs.Count > 0);
        RevertCommand = new RelayCommand(_files.Revert, () => SelectedTab?.FilePath is not null);
        RenameQueryCommand = new RelayCommand(_files.Rename, () => SelectedTab?.FilePath is not null);
        OpenContainingFolderCommand = new RelayCommand(_files.OpenContainingFolder, () => SelectedTab?.FilePath is not null);
        ClearResultsCommand = new RelayCommand(() => SelectedTab?.ClearResults(), () => SelectedTab?.HasResults == true);
        CancelAndRunCommand = new AsyncRelayCommand(_run.CancelAndRunAsync, () => SelectedTab is not null && !Debugger.IsActive);
        SetLanguageCommand = new RelayCommand<string>(
            language => SelectedTab!.Language = language!,
            language => SelectedTab is not null && !string.IsNullOrEmpty(language));
        ToggleExplorerCommand = new RelayCommand(() => IsExplorerVisible = !IsExplorerVisible);
        IncreaseFontSizeCommand = new RelayCommand(() => EditorFontSize += 1);
        DecreaseFontSizeCommand = new RelayCommand(() => EditorFontSize -= 1);
        ResetFontSizeCommand = new RelayCommand(() => EditorFontSize = 13);
        TriggerGcCommand = new RelayCommand(_shell.TriggerGc);
        ShowShortcutsCommand = new RelayCommand(_shell.ShowShortcuts);
        ShowCommandPaletteCommand = new RelayCommand(() => _shell.ShowCommandPalette());

        Commands = new CommandRegistry(exception => _reporter.Report(exception, "Command"));
        RegisterCommands();

        _connections.Reload();
        _explorer.Refresh();
        NewQuery();
    }

    public event EventHandler? SchemaRefreshRequested;

    public ObservableCollection<QueryTabViewModel> Tabs { get; } = new();

    public ObservableCollection<ExplorerNode> ExplorerRoots { get; } = new();

    public ExplorerNode? MyQueriesRoot => _explorer.MyQueriesRoot;

    public ExplorerNode? SamplesRoot => _explorer.SamplesRoot;

    public ExplorerNode? ExplorerRoot => _explorer.Root;

    public IReadOnlyList<ExplorerNode> ExplorerItems =>
        ExplorerRoot is { } root ? [root] : [];

    public bool ShowSamples => _explorer.ShowSamples;

    public bool IsMyScripts => !_explorer.ShowSamples;

    public bool IsSamples => _explorer.ShowSamples;

    /// <summary>打开 NuGet 管理窗口；安装和删除直接改当前页签头部的引用。</summary>
    private void ShowNuGetManager()
    {
        if (_packageRestorer is null)
        {
            return;
        }

        new NuGetManagerDialog(_packageRestorer, SelectedTab)
        {
            Owner = Application.Current?.MainWindow,
        }.ShowDialog();
    }

    /// <summary>首帧后装载连接与示例库：磁盘读取和建库不占启动关键路径。</summary>
    public async Task InitializeConnectionsAsync()
    {
        if (_connectionRepository is not { } repository)
        {
            return;
        }

        try
        {
            await repository.LoadAsync().ConfigureAwait(true);
            if (_initializeSampleDatabase is not null)
            {
                await Task.Run(_initializeSampleDatabase).ConfigureAwait(true);
            }

            _connections.Reload();
            // 初始空白标签没有连接头：装载完成后补选首个连接并写回头部，
            // 否则用户点运行会得到“无连接”，与装载前行为不一致。
            if (SelectedConnection is null
                && Connections.Count > 0
                && SelectedTab?.Document.Header.Connection is null)
            {
                SelectedConnection = Connections[0];
            }
        }
        catch (Exception ex)
        {
            _reporter.Report(ex, "Connections.Initialize");
            StatusText = ex.Message;
        }
    }

    /// <summary>新环境里点一下就把示例库建好、把连接登记上，再刷新 Schema。</summary>
    private void InitializeSampleDatabase()
    {
        if (_initializeSampleDatabase is null)
        {
            return;
        }

        try
        {
            _initializeSampleDatabase();
            _connections.Reload(SelectedConnection?.Id);
            SchemaRefreshRequested?.Invoke(this, EventArgs.Empty);
            StatusText = _localizer["Status.SampleInitialized"];
        }
        catch (Exception ex)
        {
            StatusText = ex.Message;
        }
    }

    public ObservableCollection<ConnectionInfo> Connections { get; } = new();

    public SchemaLoader? SchemaLoader { get; }

    public ISemanticService? SemanticService { get; }

    public DebuggerViewModel Debugger { get; }

    public bool IsDebugging => Debugger.IsActive;

    public CommandRegistry Commands { get; }

    public ConnectionInfo? SelectedConnection
    {
        get => _selectedConnection;
        set
        {
            if (SetProperty(ref _selectedConnection, value))
            {
                if (!_connections.IsSyncing)
                {
                    _connections.SyncToSelectedTab(value);
                }

                RaiseCommandStates();
            }
        }
    }

    public QueryTabViewModel? SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value))
            {
                _aiWorkspace?.NotifyChanged();
                _connections.SyncFromTab(value);
                _tabs.RecordHistory(value);
                OnPropertyChanged(nameof(EditorStatusText));
                RaiseCommandStates();
            }
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                RaiseCommandStates();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    public string ElapsedText
    {
        get => _elapsedText;
        set => SetProperty(ref _elapsedText, value);
    }

    public string LineColumnText
    {
        get => _lineColumnText;
        set => SetProperty(ref _lineColumnText, value);
    }

    public string EditorStatusText =>
        $"{_localizer.Format("Editor.Status.LineColumn", _caretLine, _caretColumn)}   UTF-8   {SelectedTab?.Language ?? "C#"}";

    public bool WordWrap
    {
        get => _wordWrap;
        set => SetProperty(ref _wordWrap, value);
    }

    /// <summary>热重载：代码改动停顿 0.9 秒后自动重跑已经运行过的查询。</summary>
    public bool HotReload
    {
        get => _hotReload;
        set => SetProperty(ref _hotReload, value);
    }

    /// <summary>
    /// 结果面板是否允许显示：关掉后运行完也不会自动弹出，直到用户重新打开。
    /// </summary>
    /// <remarks>
    /// 这是**全局偏好**而不是单标签页状态：会写回 settings.json，重启后仍生效。
    /// LINQPad 的同类开关也是持久化的——"我不想看结果区"通常是个长期习惯，
    /// 每次启动都要再关一遍就等于没这个功能。
    /// </remarks>
    public bool ShowResultsPanel
    {
        get => _showResultsPanel;
        set
        {
            if (!SetProperty(ref _showResultsPanel, value))
            {
                return;
            }

            foreach (var tab in Tabs)
            {
                tab.ResultsPanelEnabled = value;
            }

            OnPropertyChanged(nameof(ResultsPanelMenuText));
        }
    }

    /// <summary>视图菜单里的那一行：当前状态下按下去会发生什么。</summary>
    public string ResultsPanelMenuText =>
        ShowResultsPanel ? _localizer["Menu.View.HideResults"] : _localizer["Menu.View.ShowResults"];

    public bool IsDarkTheme => ThemeManager.IsDark;

    /// <summary>左侧脚本浏览器是否可见；隐藏时列宽归零，编辑区获得全部空间。</summary>
    public bool IsExplorerVisible
    {
        get => _isExplorerVisible;
        set
        {
            if (SetProperty(ref _isExplorerVisible, value))
            {
                OnPropertyChanged(nameof(ExplorerColumnWidth));
                OnPropertyChanged(nameof(ExplorerMenuText));
            }
        }
    }

    /// <summary>侧栏宽度由 GridSplitter 双向更新；隐藏时列宽归零但保留用户拖出的宽度。</summary>
    public GridLength ExplorerColumnWidth
    {
        get => new(IsExplorerVisible ? _explorerWidth : 0);
        set
        {
            if (!IsExplorerVisible || value.IsAuto || value.IsStar || value.Value <= 0)
            {
                return;
            }

            var width = Math.Clamp(value.Value, 220, 560);
            if (Math.Abs(width - _explorerWidth) > 0.5)
            {
                _explorerWidth = width;
                OnPropertyChanged();
            }
        }
    }

    public string ExplorerMenuText =>
        IsExplorerVisible ? _localizer["Menu.View.HideExplorer"] : _localizer["Menu.View.ShowExplorer"];

    /// <summary>编辑器字号；随视图菜单增减，同一会话内所有标签页共享。</summary>
    public double EditorFontSize
    {
        get => _editorFontSize;
        set => SetProperty(ref _editorFontSize, Math.Clamp(value, 9, 30));
    }

    public ObservableCollection<RecentFileMenuItem> RecentFiles { get; } = new();

    public bool HasRecentFiles => RecentFiles.Count > 0;

    public ObservableCollection<PluginCommandMenuItem> PluginCommands { get; } = new();

    public bool HasPluginCommands => PluginCommands.Count > 0;

    /// <summary>窗口级异步动作（菜单、async void 处理器）的兜底上报。</summary>
    internal void ReportUiError(Exception exception, string scope)
    {
        _reporter.Report(exception, scope);
        StatusText = _localizer["Error.Unexpected"];
    }

    public void NewQuery() => _tabs.New();

    public void OpenFile(string path) => _files.Open(path);

    public void ShowCommandPalette(string? initialQuery = null) => _shell.ShowCommandPalette(initialQuery);

    public void UpdateCaret(CaretPosition position)
    {
        _caretLine = Math.Max(1, position.Line);
        _caretColumn = Math.Max(1, position.Column);
        LineColumnText = _localizer.Format("Editor.Status.LineColumn", _caretLine, _caretColumn);
        OnPropertyChanged(nameof(EditorStatusText));
    }

    public async Task ShutdownAsync()
    {
        _recovery.StopTimer();
        // 全程回到 UI 线程：StopAsync 会改动绑定到界面的调试状态集合。
        await SaveRecoveryAsync();
        _run.CancelPending();
        await _debug.StopAsync("StopDebugOnShutdown");
        await _run.DisposeSessionAsync();
    }

    public void Dispose()
    {
        _plugins.Dispose();
        _recovery.StopTimer();
        _hotReloadCoordinator.Dispose();
        _run.Dispose();
        Debugger.Dispose();
    }

    private void OnRecoveryTimerTick(object? sender, EventArgs e) => _ = SaveRecoveryAsync();

    void IHotReloadHost.NotifyWorkspaceChanged() => _aiWorkspace?.NotifyChanged();

    void IHotReloadHost.RequestRun()
    {
        if (RunCommand.CanExecute(null))
        {
            RunCommand.Execute(null);
        }
    }

    ObservableCollection<QueryTabViewModel> IHotReloadHost.Tabs => Tabs;

    QueryTabViewModel? IHotReloadHost.SelectedTab => SelectedTab;

    bool IHotReloadHost.HotReload => HotReload;

    bool IHotReloadHost.IsRunning => IsRunning;

    private Task SaveRecoveryAsync() => _recovery.SaveAsync();

    /// <summary>启动时提示恢复未保存的查询（AC-RT-QF-01）。</summary>
    public Task RestoreRecoveryAsync() => _recovery.RestoreAsync();

    QueryTabViewModel? IRecoveryHost.FindReusableBlankTab() =>
        Tabs.Count == 1 &&
        !Tabs[0].IsDirty &&
        string.IsNullOrEmpty(Tabs[0].FilePath) &&
        string.IsNullOrWhiteSpace(Tabs[0].Code)
            ? Tabs[0]
            : null;

    IReadOnlyList<QueryTabViewModel> IRecoveryHost.Tabs => Tabs;

    Func<string, string, bool>? IRecoveryHost.ConfirmRecovery => _confirmRecovery ?? ConfirmRecoveryThemed;

    private static bool ConfirmRecoveryThemed(string message, string title)
    {
        var dialog = new ConfirmationDialog(title, message);
        if (Application.Current?.MainWindow is { } owner)
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }

    void IRecoveryHost.RemoveTab(QueryTabViewModel tab) => _tabs.Remove(tab);

    QueryTabViewModel IRecoveryHost.AddRecoveredTab(QueryDocument document, string? path) =>
        _tabs.Add(document, path);

    private async Task RunOrContinueAsync()
    {
        if (Debugger.CanContinue)
        {
            await Debugger.ContinueAsync().ConfigureAwait(true);
            return;
        }

        await _run.RunAsync().ConfigureAwait(true);
    }

    /// <summary>双击表/视图打开数据编辑；其余节点把对象名追加到当前查询。</summary>
    public void ActivateSchemaNode(SchemaNode node)
    {
        if (node.Kind is SchemaNodeKind.Table or SchemaNodeKind.View && _database.IsAvailable)
        {
            _ = _database.EditDataAsync(node);
            return;
        }

        _connections.ActivateNode(node);
    }

    /// <summary>Schema 树右键/管理菜单的统一入口。</summary>
    public Task ExecuteSchemaCommandAsync(SchemaCommandKind command, SchemaNode? node) => command switch
    {
        SchemaCommandKind.EditData => _database.EditDataAsync(node),
        SchemaCommandKind.NewTable => _database.CreateTableAsync(),
        SchemaCommandKind.RenameTable => _database.RenameTableAsync(node),
        SchemaCommandKind.DropTable => _database.DropTableAsync(node),
        _ => Task.CompletedTask,
    };

    private void RaiseNavigationStates()
    {
        (NavigateBackCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (NavigateForwardCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void RaiseCommandStates()
    {
        (RunCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (StartDebugCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (CancelCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (DeleteConnectionCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (EditConnectionCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CloseUnmodifiedTabsCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SaveAllCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (RevertCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RenameQueryCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (OpenContainingFolderCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ClearResultsCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CancelAndRunCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (SetLanguageCommand as RelayCommand<string>)?.RaiseCanExecuteChanged();
        RaiseNavigationStates();
    }

    private void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    QueryTabViewModel? IQueryRunHost.SelectedTab => SelectedTab;

    ConnectionInfo? IQueryRunHost.SelectedConnection => SelectedConnection;

    bool IQueryRunHost.IsRunning
    {
        get => IsRunning;
        set => IsRunning = value;
    }

    string IQueryRunHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    string IQueryRunHost.ElapsedText
    {
        get => ElapsedText;
        set => ElapsedText = value;
    }

    void IQueryRunHost.Post(Action action) => Post(action);

    QueryTabViewModel? IQueryRunHost.FindTab(string queryId) => _tabs.Find(queryId);

    ObservableCollection<QueryTabViewModel> ITabDocumentHost.Tabs => Tabs;

    QueryTabViewModel? ITabDocumentHost.SelectedTab
    {
        get => SelectedTab;
        set => SelectedTab = value;
    }

    ConnectionInfo? ITabDocumentHost.SelectedConnection => SelectedConnection;

    bool ITabDocumentHost.ShowResultsPanel => ShowResultsPanel;

    UnsavedChangesChoice ITabDocumentHost.ConfirmCloseUnsaved(QueryTabViewModel tab)
    {
        var dialog = new UnsavedChangesDialog(
            _localizer.Format("Dialog.UnsavedClose.SaveMessage", tab.Title));
        if (Application.Current?.MainWindow is { } owner)
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true ? dialog.Choice : UnsavedChangesChoice.Cancel;
    }

    bool ITabDocumentHost.TrySaveTab(QueryTabViewModel tab) => _files.TrySave(tab);

    string ITabDocumentHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    void ITabDocumentHost.RefreshExplorer() => _explorer.Refresh();

    void ITabDocumentHost.OnBreakpointsChanged(QueryTabViewModel tab) => _debug.OnBreakpointsChanged(tab);

    void ITabDocumentHost.OnTabClosing(QueryTabViewModel tab)
    {
        if (tab.IsRunning)
        {
            _ = _run.CancelAsync();
        }

        if (Debugger.IsDebuggingTab(tab))
        {
            _ = _debug.StopAsync("StopDebugOnClose");
        }
    }

    void ITabDocumentHost.RaiseCommandStates() => RaiseCommandStates();

    void ITabDocumentHost.RaiseNavigationStates() => RaiseNavigationStates();

    ObservableCollection<ConnectionInfo> IConnectionHost.Connections => Connections;

    ConnectionInfo? IConnectionHost.SelectedConnection
    {
        get => SelectedConnection;
        set => SelectedConnection = value;
    }

    QueryTabViewModel? IConnectionHost.SelectedTab => SelectedTab;

    SchemaLoader? IConnectionHost.SchemaLoader => SchemaLoader;

    string IConnectionHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    void IConnectionHost.RefreshSchema() => SchemaRefreshRequested?.Invoke(this, EventArgs.Empty);

    ConnectionInfo? IDatabaseHost.SelectedConnection => SelectedConnection;

    string IDatabaseHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    void IDatabaseHost.RefreshSchema() => SchemaRefreshRequested?.Invoke(this, EventArgs.Empty);

    async Task<QueryConnection> IDatabaseHost.ResolveConnectionAsync(
        ConnectionInfo connection,
        CancellationToken cancellationToken)
    {
        if (_resolveConnection is not null)
        {
            return await _resolveConnection(connection, cancellationToken).ConfigureAwait(true);
        }

        return new QueryConnection
        {
            Name = connection.Name,
            DriverId = connection.DriverId,
            ConnectionString = connection.ConnectionString ?? string.Empty,
            AttachFile = connection.AttachFile,
        };
    }

    QueryTabViewModel? IDebugHost.SelectedTab => SelectedTab;

    bool IDebugHost.IsRunning => IsRunning;

    DebuggerViewModel IDebugHost.Debugger => Debugger;

    string IDebugHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    QueryTabViewModel? IPluginHost.SelectedTab => SelectedTab;

    string IPluginHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    ObservableCollection<PluginCommandMenuItem> IPluginHost.PluginCommands => PluginCommands;

    void IPluginHost.RaisePluginCommandsChanged() => OnPropertyChanged(nameof(HasPluginCommands));

    void IPluginHost.RefreshConnectionDrivers(IEnumerable<ConnectionDriverOption> drivers) =>
        _connections.RefreshDrivers(drivers);

    bool IShellCommandHost.ShowResultsPanel
    {
        get => ShowResultsPanel;
        set => ShowResultsPanel = value;
    }

    string IShellCommandHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    UiPreferences IShellCommandHost.Preferences => _preferences;

    void IShellCommandHost.SetPreferences(UiPreferences preferences) => _preferences = preferences;

    void IShellCommandHost.NotifyThemeChanged() => OnPropertyChanged(nameof(IsDarkTheme));

    void IShellCommandHost.SetExplorerMode(bool samples) => _explorer.SetMode(samples);

    ObservableCollection<ExplorerNode> IExplorerHost.ExplorerRoots => ExplorerRoots;

    ObservableCollection<RecentFileMenuItem> IExplorerHost.RecentFiles => RecentFiles;

    void IExplorerHost.NotifyExplorerChanged()
    {
        OnPropertyChanged(nameof(MyQueriesRoot));
        OnPropertyChanged(nameof(SamplesRoot));
        OnPropertyChanged(nameof(ExplorerRoot));
        OnPropertyChanged(nameof(ExplorerItems));
        OnPropertyChanged(nameof(ShowSamples));
        OnPropertyChanged(nameof(IsMyScripts));
        OnPropertyChanged(nameof(IsSamples));
        OnPropertyChanged(nameof(HasRecentFiles));
    }

    void IExplorerHost.OpenFile(string path) => OpenFile(path);

    string IReferenceHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }
}

/// <summary>“文件 → 最近打开”菜单项：显示名 + 打开命令。</summary>
public sealed record RecentFileMenuItem(string Display, ICommand Command);
