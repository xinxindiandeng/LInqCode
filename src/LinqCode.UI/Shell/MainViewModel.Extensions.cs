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
    /// <summary>启动时静默检查更新：有可用版本才写状态栏，网络/清单问题不弹窗。</summary>
    private async Task CheckUpdatesOnStartAsync()
    {
        try
        {
            var report = await _updateService!.CheckAsync().ConfigureAwait(true);
            if (report is { IsValid: true, CanApply: true, Version.Length: > 0 })
            {
                StatusText = _localizer.Format("Status.UpdateAvailable", report.Version);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 启动检查失败不影响使用：用户可以到「帮助 → 检查更新」里看逐条失败原因。
            _reporter.Report(ex, "CheckUpdatesOnStart");
        }
    }

    /// <summary>打开工具与运维窗口并直达指定页签。</summary>
    private void OpenTools(ToolsTab tab) =>
        new ToolsWindow(tab, _connectionRepository, _updateService, _diagnosticsQuery)
        {
            Owner = Application.Current?.MainWindow,
        }.ShowDialog();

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

    /// <summary>按当前页签头部还原 NuGet 依赖，不运行查询；缓存命中时只读本地目录，不联网。</summary>
    private async Task RestoreNuGetDependenciesAsync()
    {
        if (SelectedTab is not { } tab || _packageRestorer is null)
        {
            return;
        }

        var references = tab.Document.EffectiveNuGetReferences;
        if (references.Count == 0)
        {
            StatusText = _localizer["Status.NoNuGetReferences"];
            return;
        }

        var packages = references
            .Select(reference => new PackageRef(reference.Id, reference.Version ?? string.Empty))
            .ToArray();

        try
        {
            StatusText = _localizer["Status.Restoring"];
            var restored = await _packageRestorer.RestoreAsync(packages, CancellationToken.None).ConfigureAwait(true);
            // 把路径交给编辑器，语义分析才和真实编译同口径。
            tab.ApplyRestoredReferences(tab.ReferenceKey, restored);
            StatusText = _localizer.Format("Status.NuGetRestored", packages.Length);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _reporter.Report(ex, "RestoreNuGet");
            StatusText = _localizer.Format("Status.NuGetRestoreFailed", ex.Message);
        }
    }

    /// <summary>
    /// 切到某页签时静默预还原它的 NuGet 引用，让编辑器诊断与真实编译同口径。
    /// </summary>
    /// <remarks>
    /// 失败不弹窗也不写状态栏：运行或「还原 NuGet 依赖」会给出具体原因，这里只留错误报告。
    /// 引用签名没变时直接跳过（<see cref="QueryTabViewModel.ReferencesRestored"/>），避免反复联网。
    /// </remarks>
    private async Task PreloadReferencesAsync(QueryTabViewModel? tab)
    {
        if (tab is null || _packageRestorer is null || tab.ReferencesRestored)
        {
            return;
        }

        var key = tab.ReferenceKey;
        var references = tab.Document.EffectiveNuGetReferences;
        if (references.Count == 0)
        {
            tab.ApplyRestoredReferences(key, Array.Empty<string>());
            return;
        }

        var packages = references
            .Select(reference => new PackageRef(reference.Id, reference.Version ?? string.Empty))
            .ToArray();

        try
        {
            var restored = await _packageRestorer.RestoreAsync(packages, CancellationToken.None).ConfigureAwait(true);
            tab.ApplyRestoredReferences(key, restored);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _reporter.Report(ex, "NuGetPreload");
        }
    }

    /// <summary>
    /// 打开「引用与属性」；用户点确定后把三份清单写回当前页签的文档头部。
    /// </summary>
    /// <remarks>
    /// 传给对话框的是头部副本：取消时原文档一个字段都不动，
    /// 也避免用户在对话框里改了一半就点关闭、把半成品留在页签上。
    /// </remarks>
    private void ShowReferences()
    {
        if (SelectedTab is not { } tab)
        {
            return;
        }

        var directory = tab.FilePath is { Length: > 0 } path ? Path.GetDirectoryName(path) : null;
        var dialog = new Dialogs.ReferencesDialog(tab.Document.Header.Clone(), directory)
        {
            Owner = Application.Current?.MainWindow,
        };

        if (dialog.ShowDialog() == true)
        {
            tab.EditHeader(dialog.Editor.ApplyTo);
        }
    }

    public ObservableCollection<PluginCommandMenuItem> PluginCommands { get; } = new();

    public bool HasPluginCommands => PluginCommands.Count > 0;

    /// <summary>本机是否装了 ILSpy；没有时「在 ILSpy 中查看」菜单置灰。</summary>
    public bool IsILSpyAvailable => ILSpyLocator.Find() is not null;

    /// <summary>用 ILSpy 打开当前查询最近一次编译产物。</summary>
    public void ReflectInILSpy()
    {
        if (ILSpyLocator.Find() is not { } executable)
        {
            StatusText = _localizer["Status.ILSpyUnavailable"];
            return;
        }

        if (SelectedTab?.CompiledAssemblyPath is not { Length: > 0 } assemblyPath)
        {
            StatusText = _localizer["Status.ILSpyNeedsRun"];
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                executable,
                $"\"{assemblyPath}\"")
            {
                UseShellExecute = true,
            });
            StatusText = _localizer["Status.ILSpyLaunched"];
        }
        catch (Exception ex)
        {
            ReportUiError(ex, "ILSpy");
        }
    }

    public void ShowCommandPalette(string? initialQuery = null) => _shell.ShowCommandPalette(initialQuery);

    QueryTabViewModel? IPluginHost.SelectedTab => SelectedTab;

    string IPluginHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

    ObservableCollection<PluginCommandMenuItem> IPluginHost.PluginCommands => PluginCommands;

    void IPluginHost.RaisePluginCommandsChanged() => OnPropertyChanged(nameof(HasPluginCommands));

}
