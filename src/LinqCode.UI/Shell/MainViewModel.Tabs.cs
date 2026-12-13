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

public partial class MainViewModel
{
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
                // 与 Arc 打开文档即预还原一致：编辑器诊断要按真实的包引用算。
                _ = PreloadReferencesAsync(value);
            }
        }
    }

    public void NewQuery() => _tabs.New(QueryLanguageSetting.ToKind(_preferences.DefaultLanguage));

    public void OpenFile(string path) => _files.Open(path);

    /// <summary>打开脚本/示例并立刻运行（资源管理器右键「打开并运行」）。</summary>
    /// <remarks>
    /// 打开失败时 <see cref="OpenFile"/> 已经把原因写到弹窗，且不会产生当前标签，
    /// 这里再判一次 <see cref="SelectedTab"/> 就不会拿着上一条查询去跑。
    /// </remarks>
    public void OpenAndRun(string path)
    {
        OpenFile(path);
        if (SelectedTab is not null && RunCommand.CanExecute(null))
        {
            RunCommand.Execute(null);
        }
    }

    ObservableCollection<QueryTabViewModel> IHotReloadHost.Tabs => Tabs;

    QueryTabViewModel? IHotReloadHost.SelectedTab => SelectedTab;

    bool IHotReloadHost.HotReload => HotReload;

    bool IHotReloadHost.IsRunning => IsRunning;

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

}
