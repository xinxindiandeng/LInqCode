using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Input;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Localization;
using LinqCode.UI.Mvvm;
using LinqCode.UI.Shell;

namespace LinqCode.UI.Debugging;

public sealed partial class DebuggerViewModel
{
    public bool IsDebuggingTab(QueryTabViewModel? tab) => IsActive && tab is not null && ReferenceEquals(_tab, tab);

    public async Task StartAsync(
        QueryTabViewModel tab,
        DebugLaunchOptions options,
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(options);
        if (_factory is null)
        {
            throw new DebugSessionException(DebugMessages.NetCoreDbgMissing) { Code = DebugErrorCodes.AdapterNotFound };
        }

        await StopAsync().ConfigureAwait(true);

        // 异常断点是本视图模型的勾选状态，不是调用方的知识：在这里覆盖一次，
        // 调用方（Shell / 命令行）就不必知道面板上有哪两个开关。
        options = options with { ExceptionBreakpoints = ExceptionOptions };

        var session = _factory.Create();
        _starting = true;
        _session = session;
        _tab = tab;
        // 握手之前不知道适配器能做什么：先按「不支持」显示，等 initialize 响应回来再改。
        SupportsSetNextStatement = false;
        _frameVersion++;
        Frames.ClearAll();
        Locals.ClearAll();
        SelectedFrame = null;
        Breakpoints.ClearAll();
        ClearOutput();
        _valueTracker.Clear();
        LoadSource(tab);
        ExecutionLine = 0;
        tab.IsDebugging = true;
        tab.VerifiedBreakpoints.ClearAll();

        session.StateChanged += OnStateChanged;
        session.Stopped += OnStopped;
        session.BreakpointsChanged += OnBreakpointsChanged;
        session.Output += OnOutput;
        session.Terminated += OnTerminated;

        try
        {
            // 初始断点（含内部的入口断点）由 StartAsync 一次下发，返回值即用户断点的验证状态。
            // 这里不能再补一次 SetBreakpointsAsync：那会提前撤掉入口断点，“先停在第一行”就失效了。
            var verified = await session.StartAsync(options, breakpoints, cancellationToken).ConfigureAwait(true);
            ApplyBreakpointResults(tab, verified);
            // 能力随 initialize 响应一起到达，此刻才有资格决定「设置下一语句」能不能点。
            SupportsSetNextStatement = session.Capabilities.SupportsSetNextStatement;
            if (!ReferenceEquals(_session, session))
            {
                // 目标在启动阶段就已结束：终止事件未能代管会话，这里补做释放。
                await session.DisposeAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            AppendOutput(ex.Message);
            ExecutionLine = 0;
            await session.DisposeAsync().ConfigureAwait(true);
            if (ReferenceEquals(_session, session))
            {
                _session = null;
                _tab = null;
            }

            tab.IsDebugging = false;
            UpdateState(DebugState.Terminated);
            throw;
        }
        finally
        {
            _starting = false;
        }
    }

    public async Task StopAsync()
    {
        var session = _session;
        // 先记住 tab：Terminated 事件是异步派发的，回调里 _tab 可能已被清空。
        var tab = _tab;
        if (session is null)
        {
            return;
        }

        try
        {
            await session.StopAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (DebugSessionException)
        {
        }

        await session.DisposeAsync().ConfigureAwait(true);
        if (ReferenceEquals(_session, session))
        {
            _session = null;
            _tab = null;
        }

        ResetTabState(tab);
        // 会话已作废：此时恢复断点只会更新界面状态，不会往死掉的会话里重发。
        RestoreSuspendedBreakpoints(tab);
        ExecutionLine = 0;
        _valueTracker.Clear();
        UpdateState(DebugState.Terminated);
    }

    public void Dispose()
    {
        var session = _session;
        _session = null;
        if (session is null)
        {
            return;
        }

        try
        {
            Task.Run(async () =>
                {
                    try
                    {
                        await session.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (DebugSessionException)
                    {
                    }

                    await session.DisposeAsync().ConfigureAwait(false);
                })
                .Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
        }
    }

    private void OnStateChanged(object? sender, DebugStateChangedEventArgs e) => Post(() => UpdateState(e.State));

    private void OnBreakpointsChanged(object? sender, IReadOnlyList<DebugBreakpoint> breakpoints) =>
        Post(() =>
        {
            if (_tab is { } tab)
            {
                ApplyBreakpointResults(tab, breakpoints);
            }
        });

    private void OnStopped(object? sender, DebugStoppedEventArgs e) => Post(() => _ = RunGuardedAsync(async () =>
    {
        UpdateState(DebugState.Paused);
        if (_session is { } session)
        {
            ExecutionLine = session.CurrentLine ?? 0;
        }

        if (e.IsException)
        {
            // 异常停下和断点停下在面板上看起来一样，用户会以为是断点没生效。
            // 状态栏换一句文案，并把异常类型/消息写进适配器输出（没有说明时至少还有这一句）。
            StateText = _localizer["Debug.State.PausedException"];
            AppendOutput(
                string.IsNullOrWhiteSpace(e.Description)
                    ? _localizer["Debug.Exception.Unnamed"]
                    : _localizer.Format("Debug.Exception.Stopped", e.Description));
        }

        RestoreSuspendedBreakpoints(_tab);
        await RefreshFramesAsync();
    }));

    private void OnTerminated(object? sender, EventArgs e) => Post(() => _ = RunGuardedAsync(async () =>
    {
        var tab = _tab;
        var session = _session;
        _session = null;
        _tab = null;
        ResetTabState(tab);
        // 会话已作废：此时恢复断点只会更新界面状态，不会往死掉的会话里重发。
        RestoreSuspendedBreakpoints(tab);
        ExecutionLine = 0;
        _valueTracker.Clear();
        ClearPausedState();
        UpdateState(DebugState.Terminated);

        if (session is not null)
        {
            // 启动阶段尚未结束时由 StartAsync 负责释放，避免提前销毁正在使用的取消令牌。
            if (!_starting)
            {
                try
                {
                    await session.DisposeAsync().ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                }
                catch (DebugSessionException)
                {
                }
            }
        }
    }));

    private void OnOutput(object? sender, DebugOutputEventArgs e) => Post(() => AppendOutput(e.Text));

    private void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.BeginInvoke(action);
    }

    private void Post(Func<Task> action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            _ = action();
            return;
        }

        dispatcher.BeginInvoke(new Action(() => _ = action()));
    }
}
