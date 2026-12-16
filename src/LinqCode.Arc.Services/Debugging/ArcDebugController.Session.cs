using System.Text;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

public sealed partial class ArcDebugController
{
    public async Task StartAsync(
        ArcDocument document,
        DebugLaunchOptions options,
        IReadOnlyList<BreakpointSpec> breakpoints,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(options);
        if (_factory is null)
        {
            throw new DebugSessionException(DebugMessages.NetCoreDbgMissing) { Code = DebugErrorCodes.AdapterNotFound };
        }

        await StopAsync().ConfigureAwait(true);

        // 异常断点是本控制器的勾选状态：与 WPF 版同口径，在启动处覆盖，
        // 让文档层与组合根不必知道面板上有哪两个开关。
        options = options with { ExceptionBreakpoints = ExceptionOptions };

        var session = _factory.Create();
        _starting = true;
        _session = session;
        _document = document;
        // 握手前不知道适配器能力：先按「不支持」呈现，initialize 回来后再改。
        SupportsSetNextStatement = false;
        _frameVersion++;
        Frames.ClearAll();
        Locals.ClearAll();
        SelectedFrame = null;
        Breakpoints.ClearAll();
        ClearOutput();
        _valueTracker.Clear();
        LoadSource(document);
        ExecutionLine = 0;
        document.VerifiedBreakpoints.ClearAll();
        document.IsDebugging = true;

        session.StateChanged += OnStateChanged;
        session.Stopped += OnStopped;
        session.BreakpointsChanged += OnBreakpointsChanged;
        session.Output += OnOutput;
        session.Terminated += OnTerminated;

        try
        {
            // 初始断点（含内部的入口断点）由 StartAsync 一次下发；返回值即用户断点的验证状态。
            var verified = await session.StartAsync(options, breakpoints, cancellationToken).ConfigureAwait(true);
            ApplyBreakpointResults(document, verified);
            // 能力随 initialize 响应一起到达，此刻才决定「设置下一语句」能不能点。
            SupportsSetNextStatement = session.Capabilities.SupportsSetNextStatement;
            if (!ReferenceEquals(_session, session))
            {
                // 目标在启动阶段就结束了：终止事件未能代管会话，这里补做释放。
                await session.DisposeAsync().ConfigureAwait(true);
            }
        }
        catch
        {
            // 错误不再写这里：rethrow 后由文档层 ReportFailure 统一回执到「调试」页，
            // 避免同一条错误既进适配器输出又进文档输出（用户会看到两遍）。
            ExecutionLine = 0;
            await session.DisposeAsync().ConfigureAwait(true);
            if (ReferenceEquals(_session, session))
            {
                _session = null;
                _document = null;
            }

            document.IsDebugging = false;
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
        var document = _document;
        if (session is null)
        {
            return;
        }

        // 先摘掉引用再释放：适配器停止时可能同步触发 Terminated，
        // 事件处理器看到会话仍在就会再 Dispose 一次。
        _session = null;
        _document = null;

        try
        {
            await session.StopAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (DebugSessionException)
        {
        }

        await session.DisposeAsync().ConfigureAwait(true);

        RestoreSuspendedBreakpoints(document);
        ResetDocumentState(document);
        ExecutionLine = 0;
        _valueTracker.Clear();
        UpdateState(DebugState.Terminated);
    }

    /// <summary>把事件里的异步回调包一层兜底：投递出去的是 async void，漏网的异常会直接落到全局异常处理。</summary>
    private async Task RunGuardedAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is DebugSessionException or ObjectDisposedException or OperationCanceledException)
        {
            // 会话刚被停掉时的预期竞态：写进适配器输出即可，不能冒泡。
            AppendOutput(ex.Message);
        }
    }

    public void Dispose()
    {
        var session = _session;
        _session = null;
        var document = _document;
        _document = null;
        ResetDocumentState(document);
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

    private void OnStopped(object? sender, DebugStoppedEventArgs e) => _post(() => _ = RunGuardedAsync(async () =>
    {
        UpdateState(DebugState.Paused);
        if (_session is { } session)
        {
            ExecutionLine = session.CurrentLine ?? 0;
        }

        if (e.IsException)
        {
            // 异常停下与断点停下在面板上长得一样，用户会以为断点没生效：
            // 状态栏换一句文案，并把异常类型/消息写进适配器输出区。
            StateText = Loc("Debug.State.PausedException", "已暂停（异常）");
            AppendOutput(
                string.IsNullOrWhiteSpace(e.Description)
                    ? Loc("Debug.Exception.Unnamed", "调试器因异常暂停（适配器未提供详细信息）。")
                    : ArcLocalizationHub.Current?.Format("Debug.Exception.Stopped", e.Description)
                        ?? $"异常中断：{e.Description}");
        }

        RestoreSuspendedBreakpoints(_document);
        await RefreshFramesAsync().ConfigureAwait(true);
    }));

    private void OnTerminated(object? sender, EventArgs e) => _post(() => _ = RunGuardedAsync(async () =>
    {
        var document = _document;
        var session = _session;
        _session = null;
        _document = null;
        ResetDocumentState(document);
        ExecutionLine = 0;
        _valueTracker.Clear();
        ClearPausedState();
        UpdateState(DebugState.Terminated);
        RestoreSuspendedBreakpoints(document);

        if (session is not null && !_starting)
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
    }));
}
