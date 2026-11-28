using System.ComponentModel;
using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Database;
using LinqCode.Abstractions.Updates;
using LinqCode.Arc.Services.Ai;
using LinqCode.Arc.Services.Connections;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Explorer;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Instructions;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Arc.Services.Plugins;
using LinqCode.Arc.Services.Settings;
using LinqCode.Core.Results;
using LinqCode.Core.Settings;

namespace LinqCode.Arc.Shell;

/// <summary>
/// 主窗口的视图模型：只做「把服务层的三样东西摆在一起 + 处理点击」，不持有任何业务逻辑。
/// </summary>
/// <remarks>
/// 为什么界面侧还要多这一层：窗口的 DataContext 只能是一个对象，而数据来自三个独立的服务
/// （文档宿主 / 插件门面 / 资源管理器）。这里把它们聚合起来，顺便给「我的脚本 ↔ 示例」
/// 这类纯界面状态留个位置；真正的逻辑仍然留在 <see cref="ArcDocumentHost"/> 里，
/// 让离屏验收能在没有窗口的情况下把主链路跑完。
/// </remarks>
public sealed class ShellViewModel : ObservableObject
{
    private bool _isSamples;
    private bool _suppressPreferenceSave;
    private string? _updateNotice;

    public ShellViewModel(
        ArcDocumentHost documents,
        ArcPluginService plugins,
        ArcExplorerService explorer,
        ArcPreferencesSession? preferences = null,
        ArcConnectionService? connections = null,
        ArcSchemaService? schema = null,
        ArcAiAssistantService? ai = null,
        ArcInstructionService? instructions = null,
        ITableDataService? tableData = null,
        IUpdateService? updates = null)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(plugins);
        ArgumentNullException.ThrowIfNull(explorer);

        Documents = documents;
        Plugins = plugins;
        Explorer = explorer;
        Preferences = preferences;
        Connections = connections;
        Schema = schema;
        Ai = ai;
        Instructions = instructions;
        TableData = tableData;
        Updates = updates;
        Database = new DatabaseTools(this);

        ShowMyScriptsCommand = new RelayCommand(() => ShowExplorer(showSamples: false));
        ShowSamplesCommand = new RelayCommand(() => ShowExplorer(showSamples: true));
        ToggleResultsCommand = new RelayCommand(() => Settings.IsResultsVisible = !Settings.IsResultsVisible);
        IncreaseFontSizeCommand = new RelayCommand(() => Settings.FontSize += 1);
        DecreaseFontSizeCommand = new RelayCommand(() => Settings.FontSize -= 1);
        ResetFontSizeCommand = new RelayCommand(() => Settings.FontSize = 13);
        TriggerGcCommand = new RelayCommand(TriggerGc);
        ShowAiPanelCommand = new RelayCommand(ShowAiPanel);

        if (preferences is not null)
        {
            Settings.PropertyChanged += OnSettingsChanged;
        }

        if (schema is not null)
        {
            schema.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(ArcSchemaService.HasRoots) or nameof(ArcSchemaService.IsEmpty) or null)
                {
                    RaiseSchemaEmptyChanged();
                }
            };
        }

        // 内置示例库首次启动就有：把样例连接挂在开局标签上，切到 SQL 就能直接跑。
        if (documents.ActiveDocument is { Connection: null } initial &&
            connections?.FindByName(ArcConnectionService.SampleConnectionName) is { } sample)
        {
            initial.Connection = sample;
        }

        // 脚本目录是异步扫描的：列表空了/有了，空态提示要跟着变。
        Explorer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ArcExplorerService.HasScripts) or null)
            {
                RaisePropertyChanged(nameof(ShowScriptsEmpty));
            }
        };

        // AI 页的设置按钮要弹壳层对话框；文档是后建的，所以新标签也要接上。
        documents.Documents.CollectionChanged += (_, _) => AttachAiPanels();
        AttachAiPanels();
    }

    public ArcDocumentHost Documents { get; }

    public ArcPluginService Plugins { get; }

    public ArcExplorerService Explorer { get; }

    /// <summary>连接仓库与内置示例库；离屏验收可以为空。</summary>
    public ArcConnectionService? Connections { get; }

    /// <summary>检查更新端口；为空时工具窗口如实提示未装配。</summary>
    public IUpdateService? Updates { get; }

    /// <summary>左侧连接树的懒加载数据源。</summary>
    public ArcSchemaService? Schema { get; }

    /// <summary>AI 会话门面；未装配时为 null，输出面板显示未接入提示。</summary>
    public ArcAiAssistantService? Ai { get; }

    /// <summary>指令目录门面，供原生指令助手窗口检索。</summary>
    public ArcInstructionService? Instructions { get; }

    /// <summary>表数据服务；未装配时数据库工具只保留连接管理入口。</summary>
    public ITableDataService? TableData { get; }

    /// <summary>建库、建表与表数据编辑；对话框与文件选择都在界面层完成。</summary>
    public DatabaseTools Database { get; }

    /// <summary>当前标签的 AI 面板；没有装配 AI 时为 null。</summary>
    public ArcAiPanelModel? ActiveAiPanel => Documents.ActiveDocument?.Output.Ai;

    /// <summary>壳层挂上的 AI 设置对话框；服务层不认识窗口。</summary>
    public Func<ArcAiPanelModel, Task>? AiConfigurator { get; set; }

    private void AttachAiPanels()
    {
        foreach (var document in Documents.Documents)
        {
            if (document.Output.Ai is not { } panel)
            {
                continue;
            }

            panel.ConfigureAsync = () => AiConfigurator?.Invoke(panel) ?? Task.CompletedTask;
        }
    }

    public bool ShowSchemaEmpty => Schema is null || Schema.IsEmpty;

    public bool ShowSchemaNotEmpty => !ShowSchemaEmpty;

    /// <summary>壳层开关（换行 / 热重载 / 深色 / 资源管理器显隐）。</summary>
    public ArcShellSettings Settings => Documents.Settings;

    /// <summary>设置快照与落盘；离屏验收不注入，此时界面开关只在本次会话里有效。</summary>
    public ArcPreferencesSession? Preferences { get; }

    /// <summary>
    /// 把启动时读到的偏好灌进壳层开关。主题已由调用方解析成具体明暗，
    /// 这里不回写 <c>Theme</c>，否则「跟随系统」会在第一次启动时被固定成当时的明暗。
    /// </summary>
    public void ApplyPreferences(ArcPreferences preferences, bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        _suppressPreferenceSave = true;
        try
        {
            Settings.WordWrap = preferences.WordWrap;
            Settings.ShowLineNumbers = preferences.ShowLineNumbers;
            Settings.TabSize = preferences.TabSize;
            Settings.UseSpaces = preferences.UseSpaces;
            Settings.HotReload = preferences.HotReload;
            Settings.IsExplorerVisible = preferences.ShowExplorer;
            Settings.IsResultsVisible = preferences.ShowResultsPanel;
            Settings.FontSize = preferences.FontSize;
            Settings.ResultsToGrid = preferences.ResultsToGrid;
            Settings.AutoGenerateHeadings = preferences.AutoGenerateHeadings;
            Settings.ShowStatusBar = preferences.ShowStatusBar;
            Settings.HighlightCurrentLine = preferences.HighlightCurrentLine;
            Settings.ShowWhitespace = preferences.ShowWhitespace;
            Settings.IndentGuides = preferences.IndentGuides;
            Settings.AutoCloseBrackets = preferences.AutoCloseBrackets;
            Settings.DefaultLanguage = QueryLanguageSetting.ToDisplayName(preferences.DefaultLanguage);
            Settings.IsDarkTheme = isDarkTheme;
            ApplyResultDisplayOptions();
        }
        finally
        {
            _suppressPreferenceSave = false;
        }
    }

    /// <summary>
    /// 设置弹窗保存后调用：灌进壳层开关，并把整份偏好落盘一次。
    /// </summary>
    /// <remarks>
    /// 不复用 <see cref="ApplyPreferences"/> 之后逐个开关写回：那样会把「跟随系统」写死成当时的明暗，
    /// 也会因为每个开关各触发一次保存而写四遍盘。这里直接存弹窗给的那份快照，主题字符串原样保留。
    /// </remarks>
    public void ApplySettings(ArcPreferences preferences, bool isDarkTheme)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ApplyPreferences(preferences, isDarkTheme);
        Preferences?.Save(preferences);
    }

    /// <summary>系统主题变化时由界面调用；<c>Theme=system</c> 时跟随，但不把 system 改写成具体值。</summary>
    public void ApplySystemTheme(bool isDarkTheme)
    {
        _suppressPreferenceSave = true;
        try
        {
            Settings.IsDarkTheme = isDarkTheme;
        }
        finally
        {
            _suppressPreferenceSave = false;
        }
    }

    /// <summary>启动时发现的可用更新 / 回滚提示；空表示没有。</summary>
    public string? UpdateNotice
    {
        get => _updateNotice;
        internal set
        {
            if (SetProperty(ref _updateNotice, value))
            {
                RaisePropertyChanged(nameof(HasUpdateNotice));
            }
        }
    }

    public bool HasUpdateNotice => !string.IsNullOrEmpty(_updateNotice);

    /// <summary>启动时静默检查更新：只有发现可安装的新版本才提示，未装配或失败都不打扰。</summary>
    public async Task CheckUpdatesOnStartAsync()
    {
        if (Updates is null)
        {
            return;
        }

        try
        {
            var report = await Updates.CheckAsync().ConfigureAwait(true);
            if (report is { IsValid: true, CanApply: true, Version.Length: > 0 })
            {
                UpdateNotice = ArcLocalizationHub.Current?.Format("Status.UpdateAvailable", report.Version);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 启动检查失败不弹窗：用户可以到「工具 → 检查更新」看逐条原因。
        }
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressPreferenceSave || Preferences is null)
        {
            return;
        }

        // 只有壳层开关值得落盘。
        if (e.PropertyName is not (nameof(ArcShellSettings.WordWrap)
            or nameof(ArcShellSettings.ShowLineNumbers)
            or nameof(ArcShellSettings.TabSize)
            or nameof(ArcShellSettings.UseSpaces)
            or nameof(ArcShellSettings.HotReload)
            or nameof(ArcShellSettings.IsExplorerVisible)
            or nameof(ArcShellSettings.IsResultsVisible)
            or nameof(ArcShellSettings.FontSize)
            or nameof(ArcShellSettings.ResultsToGrid)
            or nameof(ArcShellSettings.AutoGenerateHeadings)
            or nameof(ArcShellSettings.ShowStatusBar)
            or nameof(ArcShellSettings.HighlightCurrentLine)
            or nameof(ArcShellSettings.ShowWhitespace)
            or nameof(ArcShellSettings.IndentGuides)
            or nameof(ArcShellSettings.AutoCloseBrackets)
            or nameof(ArcShellSettings.IsDarkTheme)))
        {
            return;
        }

        ApplyResultDisplayOptions();

        var theme = e.PropertyName == nameof(ArcShellSettings.IsDarkTheme)
            ? Settings.IsDarkTheme ? "dark" : "light"
            : Preferences.Current.Theme;

        Preferences.Save(Preferences.Current with
        {
            Theme = theme,
            WordWrap = Settings.WordWrap,
            ShowLineNumbers = Settings.ShowLineNumbers,
            TabSize = Settings.TabSize,
            UseSpaces = Settings.UseSpaces,
            HotReload = Settings.HotReload,
            ShowExplorer = Settings.IsExplorerVisible,
            ShowResultsPanel = Settings.IsResultsVisible,
            FontSize = Settings.FontSize,
            ResultsToGrid = Settings.ResultsToGrid,
            AutoGenerateHeadings = Settings.AutoGenerateHeadings,
            ShowStatusBar = Settings.ShowStatusBar,
            HighlightCurrentLine = Settings.HighlightCurrentLine,
            ShowWhitespace = Settings.ShowWhitespace,
            IndentGuides = Settings.IndentGuides,
            AutoCloseBrackets = Settings.AutoCloseBrackets,
        });
    }

    /// <summary>把结果展示开关同步到内核静态状态；进程内执行直接读它，进程隔离由每次运行带到宿主。</summary>
    private void ApplyResultDisplayOptions()
    {
        ResultDisplayOptions.ToGrid = Settings.ResultsToGrid;
        ResultDisplayOptions.GenerateHeadings = Settings.AutoGenerateHeadings;
    }

    /// <summary>左侧下半区显示「示例」还是「我的脚本」。</summary>
    public bool IsSamples
    {
        get => _isSamples;
        set
        {
            if (!SetProperty(ref _isSamples, value))
            {
                return;
            }

            RaisePropertyChanged(nameof(IsMyScripts));
            RaisePropertyChanged(nameof(ShowScriptsEmpty));
        }
    }

    public bool IsMyScripts => !IsSamples;

    /// <summary>本机是否装了 ILSpy；没有时「在 ILSpy 中查看」置灰。</summary>
    public bool IsILSpyAvailable => LinqCode.Core.Tools.ILSpyLocator.Find() is not null;

    /// <summary>菜单「导航 / 视图」里的「我的脚本」：切页签并把资源管理器叫回来。</summary>
    public RelayCommand ShowMyScriptsCommand { get; }

    /// <summary>菜单「导航 / 视图」里的「示例」。</summary>
    public RelayCommand ShowSamplesCommand { get; }

    /// <summary>Ctrl+R / 菜单「视图 → 结果面板」。</summary>
    public RelayCommand ToggleResultsCommand { get; }

    /// <summary>「视图 → 字体大小」：增大 / 减小 / 重置（13）。</summary>
    public RelayCommand IncreaseFontSizeCommand { get; }

    public RelayCommand DecreaseFontSizeCommand { get; }

    public RelayCommand ResetFontSizeCommand { get; }

    /// <summary>脚本 → 触发 GC：连续执行查询后回收不再引用的编译产物。</summary>
    public RelayCommand TriggerGcCommand { get; }

    /// <summary>菜单「AI → 助手」：把输出面板切到 AI 页。</summary>
    public RelayCommand ShowAiPanelCommand { get; }

    public void ShowAiPanel()
    {
        if (Documents.ActiveDocument is not { } document)
        {
            return;
        }

        Settings.IsResultsVisible = true;
        document.Output.SelectAiTab();
    }

    /// <summary>清掉 Schema 缓存并按当前连接列表重建根节点。</summary>
    public void RefreshSchema() => Schema?.Invalidate();

    private void RaiseSchemaEmptyChanged()
    {
        RaisePropertyChanged(nameof(ShowSchemaEmpty));
        RaisePropertyChanged(nameof(ShowSchemaNotEmpty));
    }

    private void TriggerGc()
    {
        var before = GC.GetTotalMemory(forceFullCollection: false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var after = GC.GetTotalMemory(forceFullCollection: true);

        Documents.SelectedDocument?.ReportStatus(
            ArcLocalizationHub.Current?.Format("Status.GcDoneMb", before / 1048576.0, after / 1048576.0)
            ?? string.Create(CultureInfo.InvariantCulture, $"GC 完成：{before / 1048576.0:F1} MB → {after / 1048576.0:F1} MB"));
    }

    private void ShowExplorer(bool showSamples)
    {
        IsSamples = showSamples;
        Settings.IsExplorerVisible = true;
    }

    /// <summary>「我的脚本」页签下且没有脚本时显示空态提示；切到示例页签就不该再提脚本目录。</summary>
    public bool ShowScriptsEmpty => IsMyScripts && !Explorer.HasScripts;

    /// <summary>把一个脚本文件打开成新标签。读不出来就返回 null，界面据此提示。</summary>
    public ArcDocument? OpenScript(ExploredScript script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var code = Explorer.ReadScript(script);
        return code is null ? null : Documents.NewDocument(code);
    }

    /// <summary>把示例文件打开成新标签；双击分类目录时只展开/收起。</summary>
    public ArcDocument? OpenSample(ArcSampleNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Sample is not { } sample)
        {
            node.IsExpanded = !node.IsExpanded;
            return null;
        }

        ArcDocument document;
        try
        {
            document = sample.FilePath is { } path
                ? Documents.OpenFile(path)
                : Documents.NewDocument(sample.Code);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 没有文件服务（离屏验收）或文件已被移走时，退回内存里的示例正文。
            document = Documents.NewDocument(sample.Code);
        }

        if (sample.Language is { } language)
        {
            document.Language = language;
        }

        if (document.IsSqlQuery &&
            Connections?.FindByName(ArcConnectionService.SampleConnectionName) is { } connection)
        {
            document.Connection = connection;
        }

        return document;
    }

    /// <summary>执行一条插件命令，作用在当前标签上。插件不存在或未启用时静默跳过。</summary>
    public Task RunPluginAsync(ArcPluginCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command.CanRun
            ? Plugins.ExecuteAsync(command.Id, Documents.ActiveDocument, cancellationToken)
            : Task.CompletedTask;
    }
}
