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
    /// <summary>窗口级异步动作（菜单、async void 处理器）的兜底上报。</summary>
    internal void ReportUiError(Exception exception, string scope)
    {
        _reporter.Report(exception, scope);
        StatusText = _localizer["Error.Unexpected"];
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

    string IReferenceHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

}
