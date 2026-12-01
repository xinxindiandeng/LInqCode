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
    /// <summary>跳到当前调试暂停行（脚本菜单「跳到执行点」）。</summary>
    private void JumpToExecutionPoint()
    {
        if (SelectedTab is not { ExecutionLine: > 0 } tab)
        {
            StatusText = _localizer["Status.NoExecutionPoint"];
            return;
        }

        // 与双击调用栈同一套导航：先归零再赋值，重复点同一行也会再滚一次。
        tab.NavigationLine = 0;
        tab.NavigationLine = tab.ExecutionLine;
    }

    public DebuggerViewModel Debugger { get; }

    public bool IsDebugging => Debugger.IsActive;

    void IHotReloadHost.RequestRun()
    {
        if (RunCommand.CanExecute(null))
        {
            RunCommand.Execute(null);
        }
    }

    /// <summary>执行选中：只跑编辑器里选中的那段，结果进当前标签页的结果面板。</summary>
    public Task RunSelectionAsync(string selection) => _run.RunSelectionAsync(selection);

    /// <summary>
    /// 运行到光标（Ctrl+F10）。
    /// <para>
    /// 未启动时把光标行当成启动时的入口断点，一次启动就停在那里；
    /// 已暂停时在会话里插一个临时断点再继续。两条路都不产生用户可见的断点。
    /// </para>
    /// </summary>
    /// <param name="ignoreBreakpoints">
    /// 忽略已有断点：先把用户断点整批挂起（移入禁用集合），停下或结束后自动恢复。
    /// </param>
    public async Task RunToCursorAsync(int line, bool ignoreBreakpoints = false)
    {
        if (line < 1 || SelectedTab is not { } tab || IsRunning)
        {
            return;
        }

        if (Debugger.IsActive)
        {
            if (ignoreBreakpoints)
            {
                await Debugger.RunToLineIgnoringBreakpointsAsync(line).ConfigureAwait(true);
            }
            else
            {
                await Debugger.RunToLineAsync(line).ConfigureAwait(true);
            }

            return;
        }

        if (!ignoreBreakpoints)
        {
            await _debug.StartAsync(line).ConfigureAwait(true);
            return;
        }

        tab.DisableAllBreakpoints();
        Debugger.RestoreBreakpointsAfterStop = true;
        await _debug.StartAsync(line).ConfigureAwait(true);
        if (!Debugger.IsActive)
        {
            // 启动失败（如 SQL 查询不支持调试）：立刻恢复，别让断点一直挂着。
            Debugger.RestoreBreakpointsAfterStop = false;
            tab.EnableAllBreakpoints();
        }
    }

    /// <summary>运行到光标（忽略断点）：光标行取自状态栏跟踪的当前行。</summary>
    public Task RunToCursorNoBreakpointsAsync() => RunToCursorAsync(_caretLine, ignoreBreakpoints: true);

    /// <summary>启用全部断点：禁用集合按升序放回，调试器随之重新下发。</summary>
    public void EnableAllBreakpoints() => SelectedTab?.EnableAllBreakpoints();

    /// <summary>禁用全部断点：启用的行号整体移入禁用集合，不下发给调试器。</summary>
    public void DisableAllBreakpoints() => SelectedTab?.DisableAllBreakpoints();

    /// <summary>清除全部断点：启用与禁用的都删掉。</summary>
    public void ClearAllBreakpoints()
    {
        if (SelectedTab is not { } tab)
        {
            return;
        }

        tab.ClearAllBreakpoints();
        tab.VerifiedBreakpoints.ClearAll();
    }

    private async Task RunOrContinueAsync()
    {
        if (Debugger.CanContinue)
        {
            await Debugger.ContinueAsync().ConfigureAwait(true);
            return;
        }

        await _run.RunAsync().ConfigureAwait(true);
    }

    /// <summary>Script 菜单的「运行 MainN()」：指定入口执行，其余流程与 F5 完全一致。</summary>
    public Task RunEntryAsync(string entryPoint) => _run.RunAsync(entryPoint);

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

    QueryTabViewModel? IDebugHost.SelectedTab => SelectedTab;

    bool IDebugHost.IsRunning => IsRunning;

    DebuggerViewModel IDebugHost.Debugger => Debugger;

    string IDebugHost.StatusText
    {
        get => StatusText;
        set => StatusText = value;
    }

}
