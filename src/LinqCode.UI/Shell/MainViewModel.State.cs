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
    public CommandRegistry Commands { get; }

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
            PersistAppearance();
        }
    }

    /// <summary>视图菜单里的那一行：当前状态下按下去会发生什么。</summary>
    public string ResultsPanelMenuText =>
        ShowResultsPanel ? _localizer["Menu.View.HideResults"] : _localizer["Menu.View.ShowResults"];

    public bool IsDarkTheme => ThemeManager.IsDark;

    public void UpdateCaret(CaretPosition position)
    {
        _caretLine = Math.Max(1, position.Line);
        _caretColumn = Math.Max(1, position.Column);
        LineColumnText = _localizer.Format("Editor.Status.LineColumn", _caretLine, _caretColumn);
        OnPropertyChanged(nameof(EditorStatusText));
    }

    private void RaiseNavigationStates()
    {
        (NavigateBackCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (NavigateForwardCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// 点同一条菜单收敛回单面板，点另一条换成那个方向——两个勾选项既是「切到这个方向」也是「取消」，
    /// 与 Avalonia 端同一口径（共用内核里的 <see cref="ResultsPaneLayouts.Toggle"/>）。
    /// </summary>
    private void ToggleResultsSplit(ResultsPaneLayout target)
    {
        if (SelectedTab is { } tab)
        {
            tab.ResultsLayout = tab.ResultsLayout.Toggle(target);
        }
    }

    private void RaiseCommandStates()
    {        (RunCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (StartDebugCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (RunToCursorCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (SetNextStatementCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (CancelCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (RestoreNuGetDependenciesCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (DeleteConnectionCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (EditConnectionCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RenameConnectionCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (ResetConnectionNameCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (CopyDatabaseNameCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CloseUnmodifiedTabsCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SaveAllCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (RevertCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (RenameQueryCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (OpenContainingFolderCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ClearResultsCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CancelAndRunCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (SetLanguageCommand as RelayCommand<string>)?.RaiseCanExecuteChanged();
        // 布局三条都要求「有当前标签」：切标签/关标签时要同步菜单可用性。
        (SplitResultsVerticallyCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SplitResultsHorizontallyCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ToggleResultsFullScreenCommand as RelayCommand)?.RaiseCanExecuteChanged();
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

}
