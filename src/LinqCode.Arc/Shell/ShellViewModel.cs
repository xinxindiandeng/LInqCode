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
public sealed partial class ShellViewModel : ObservableObject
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
}
