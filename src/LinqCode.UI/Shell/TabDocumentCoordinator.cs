using System.Collections.ObjectModel;
using LinqCode.Abstractions.Connections;
using LinqCode.Abstractions.Execution;
using LinqCode.Abstractions.Inspection;
using LinqCode.Core.Queries;
using LinqCode.Localization;
using LinqCode.UI.Dialogs;

namespace LinqCode.UI.Shell;

/// <summary>标签页与文件命令需要的主视图能力。</summary>
internal interface ITabDocumentHost
{
    ObservableCollection<QueryTabViewModel> Tabs { get; }

    QueryTabViewModel? SelectedTab { get; set; }

    ConnectionInfo? SelectedConnection { get; }

    bool ShowResultsPanel { get; }

    string StatusText { get; set; }

    void RefreshExplorer();

    void OnBreakpointsChanged(QueryTabViewModel tab);

    /// <summary>关闭前收尾：取消仍在运行的查询、结束调试会话。</summary>
    void OnTabClosing(QueryTabViewModel tab);

    /// <summary>关闭未保存标签页前的三选一确认（保存 / 放弃 / 取消）。</summary>
    UnsavedChangesChoice ConfirmCloseUnsaved(QueryTabViewModel tab);

    /// <summary>保存指定标签页；返回 false 表示取消或失败，关闭流程应中止。</summary>
    bool TrySaveTab(QueryTabViewModel tab);

    void RaiseCommandStates();

    void RaiseNavigationStates();
}

/// <summary>标签页生命周期与前进/后退历史。</summary>
internal sealed class TabDocumentCoordinator
{
    private readonly ITabDocumentHost _host;
    private readonly ILocalizer _localizer;
    private readonly IQueryInspectionService? _inspectionService;
    private readonly Dictionary<string, QueryTabViewModel> _tabsByQueryId = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<QueryTabViewModel> _history = [];
    private int _historyIndex = -1;
    private bool _navigatingHistory;
    private int _untitledSequence;

    public TabDocumentCoordinator(
        ITabDocumentHost host,
        ILocalizer localizer,
        IQueryInspectionService? inspectionService)
    {
        _host = host;
        _localizer = localizer;
        _inspectionService = inspectionService;
    }

    public bool CanNavigateBack => _historyIndex > 0;

    public bool CanNavigateForward => _historyIndex >= 0 && _historyIndex < _history.Count - 1;

    /// <param name="kind">新建文档的语言种类；由「设置 → 默认查询语言」决定。</param>
    public void New(QueryKind kind = QueryKind.Expression) =>
        Add(new QueryDocument(new QueryHeader { Kind = kind }, string.Empty, hadHeader: false), null);

    /// <summary>沿用当前标签页的语言/连接/引用，新建一个空白脚本。</summary>
    public void NewSameProperties()
    {
        if (_host.SelectedTab is not { } source)
        {
            New();
            return;
        }

        // 借用头部的序列化 + 解析来复制：逐字段复制会漏掉以后新增的头部元素。
        var document = QueryDocument.Parse(source.Document.Header.ToHeaderText() + source.Document.NewLine);
        Add(document, null);
    }

    public QueryTabViewModel Add(QueryDocument document, string? path)
    {
        var untitledName = path is null ? _localizer.Format("Explorer.Untitled", ++_untitledSequence) : null;
        if (path is null && document.Header.Connection is null && _host.SelectedConnection is { } inherited)
        {
            // 新查询沿用当前连接，与 LINQPad 的“最近使用连接”一致；文件查询只认头部。
            document.Header.Connection = new ConnectionHeader
            {
                Id = inherited.Id == Guid.Empty ? null : inherited.Id.ToString("D"),
                DisplayName = inherited.Name,
            };
        }

        var tab = new QueryTabViewModel(document, path, _localizer, untitledName, _inspectionService);
        // 新标签页跟随全局"显示结果面板"设置：隐藏状态下运行完不该突然弹出来。
        tab.ResultsPanelEnabled = _host.ShowResultsPanel;
        tab.Breakpoints.CollectionChanged += (_, _) => _host.OnBreakpointsChanged(tab);
        tab.DisabledBreakpoints.CollectionChanged += (_, _) => _host.OnBreakpointsChanged(tab);
        _host.Tabs.Add(tab);
        _tabsByQueryId[tab.QueryId] = tab;
        _host.SelectedTab = tab;
        return tab;
    }

    public QueryTabViewModel? Find(string queryId) =>
        _tabsByQueryId.TryGetValue(queryId, out var tab) ? tab : null;

    /// <summary>仅从集合登记中移除（不留空白页、不记录历史）。</summary>
    public void Remove(QueryTabViewModel tab)
    {
        _tabsByQueryId.Remove(tab.QueryId);
        _host.Tabs.Remove(tab);
    }

    public void Close(QueryTabViewModel? tab)
    {
        // 全局快捷键（Ctrl+W）没有 CommandParameter，补成“关闭当前标签”；菜单显式传参时保持不变。
        tab ??= _host.SelectedTab;
        if (tab is null || !_host.Tabs.Contains(tab))
        {
            return;
        }

        if (tab.IsDirty)
        {
            switch (_host.ConfirmCloseUnsaved(tab))
            {
                case UnsavedChangesChoice.Cancel:
                    return;
                case UnsavedChangesChoice.Save when !_host.TrySaveTab(tab):
                    return;
            }
        }

        _host.OnTabClosing(tab);
        RemoveFromHistory(tab);
        var index = _host.Tabs.IndexOf(tab);
        _tabsByQueryId.Remove(tab.QueryId);
        _host.Tabs.Remove(tab);

        if (_host.Tabs.Count == 0)
        {
            New();
            return;
        }

        if (ReferenceEquals(_host.SelectedTab, tab) || _host.SelectedTab is null)
        {
            _host.SelectedTab = _host.Tabs[Math.Min(index, _host.Tabs.Count - 1)];
        }

        _host.RaiseCommandStates();
    }

    public void CloseAll()
    {
        // Close 在最后一个标签关闭时会自动补一个空白脚本，这里按快照遍历即可。
        foreach (var tab in _host.Tabs.ToList())
        {
            Close(tab);
        }
    }

    public void CloseUnmodified()
    {
        foreach (var tab in _host.Tabs.Where(tab => !tab.IsDirty).ToList())
        {
            if (_host.Tabs.Count == 1)
            {
                break;
            }

            Close(tab);
        }
    }

    /// <summary>记录标签切换；只在用户/程序选中不同标签时写入，历史内跳转不重复记录。</summary>
    public void RecordHistory(QueryTabViewModel? tab)
    {
        if (_navigatingHistory || tab is null)
        {
            return;
        }

        if (_historyIndex >= 0 && _historyIndex < _history.Count && ReferenceEquals(_history[_historyIndex], tab))
        {
            return;
        }

        if (_historyIndex < _history.Count - 1)
        {
            _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        }

        _history.Add(tab);
        _historyIndex = _history.Count - 1;
        _host.RaiseNavigationStates();
    }

    public void NavigateBack() => NavigateTo(_historyIndex - 1);

    public void NavigateForward() => NavigateTo(_historyIndex + 1);

    private void NavigateTo(int index)
    {
        if (index < 0 || index >= _history.Count)
        {
            return;
        }

        var target = _history[index];
        if (!_host.Tabs.Contains(target))
        {
            RemoveFromHistory(target);
            _host.RaiseNavigationStates();
            return;
        }

        _historyIndex = index;
        _navigatingHistory = true;
        try
        {
            _host.SelectedTab = target;
        }
        finally
        {
            _navigatingHistory = false;
        }

        _host.RaiseNavigationStates();
    }

    private void RemoveFromHistory(QueryTabViewModel tab)
    {
        var index = _history.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        _history.RemoveAt(index);
        if (index < _historyIndex)
        {
            _historyIndex--;
        }
        else if (index == _historyIndex)
        {
            _historyIndex = Math.Min(_historyIndex, _history.Count - 1);
        }
    }
}
