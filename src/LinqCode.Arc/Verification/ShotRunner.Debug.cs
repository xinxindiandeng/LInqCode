using System.IO;
using Avalonia.Headless;
using Avalonia.Threading;
using LinqCode.Arc.Localization;
using LinqCode.Arc.Services.Results;
using LinqCode.Arc.Services.Output;

namespace LinqCode.Arc.Verification;

internal static partial class ShotRunner
{
    /// <summary>--shot 的共享状态：拆方法前它们是 Run 的局部变量，行为一字未改。</summary>
    private sealed partial class ShotSession
    {
        public void CaptureDebugStart()
        {
            // 调试页：真的走一遍「编译 → 找适配器 → 启动失败/暂停」，
            // 无 netcoredbg 的机器上这里会留下可操作的错误，而不是把窗口带崩。
            // 样例换成带 stdout 的版本：适配器输出区要有真内容，行数徽标与错误染色才有得验。
            ClickTab(_window, _shell, _first, 0, _note);
            _first.Code = DebugShotCode;
            _first.ToggleBreakpoint(6);
            RunPumped(() => _first.StartDebugAsync());
            WaitForDebugPause(_first);
            _note($"debug start: status={_first.StatusText}, state={_first.Debug.StateText}, "
                + $"breakpoints={_first.Debug.Breakpoints.Count}, verified={_first.VerifiedBreakpoints.Count}, "
                + $"frames={_first.Debug.Frames.Count}, locals={_first.Debug.Locals.Count}, hasError={_first.HasError}"
                + $", hasOutput={_first.Debug.HasOutput}, outputLines={_first.Debug.OutputLines.Count}"
                + $", output={_first.Debug.OutputText}");
            SelectOutputTab(_first, OutputTab.Debug, _note);
            Capture(_window, _shell, Path.Combine(_directory, "arc-out-debug.png"), dark: false, _note);

            // 停住后单步一次：调用栈与局部变量只有暂停时才可能非空，截图里要看到它们。
            if (_first.Debug.IsPaused)
            {
                _first.Debug.StepOverCommand.Execute(null);
                PumpDebug(1000);
                WaitForDebugPause(_first);
                _note($"debug step: state={_first.Debug.StateText}, line={_first.Debug.ExecutionLine}, "
                    + $"frames={_first.Debug.Frames.Count}, locals={_first.Debug.Locals.Count}");
                Capture(_window, _shell, Path.Combine(_directory, "arc-out-debug-step.png"), dark: false, _note);
            }
        }

        public void CaptureDebugRunToCursor()
        {
            // 运行到光标（Ctrl+F10）：另起一次会话且不下用户断点，
            // 这样停住的一定是临时断点——若它泄漏到断点列表，下面的 breakpoints=0 断言会红。
            if (_first.Debug.IsActive)
            {
                RunPumped(() => _first.StopDebugAsync());
            }

            _first.ToggleBreakpoint(6);
            RunPumped(() => _first.RunToCursorAsync(10));
            var reachedCursor = WaitForDebugLine(_first, 10);
            _note($"debug run-to-cursor: reached={reachedCursor}, line={_first.Debug.ExecutionLine}, "
                + $"state={_first.Debug.StateText}, breakpoints={_first.Debug.Breakpoints.Count}, "
                + $"verified={_first.VerifiedBreakpoints.Count}");
            if (_first.Debug.IsPaused)
            {
                if (!reachedCursor)
                {
                    throw new InvalidOperationException(
                        $"运行到光标没有停在预期行：期望 10，实际 {_first.Debug.ExecutionLine}。");
                }

                if (_first.Debug.Breakpoints.Count != 0)
                {
                    throw new InvalidOperationException(
                        $"运行到光标的临时断点泄漏到了断点列表：{_first.Debug.Breakpoints.Count} 条。");
                }
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-out-debug-runcursor.png"), dark: false, _note);
        }

        public void CaptureDebugWatch()
        {
            // 监视窗口（G3）：接着上面停在 10 行的会话加两条表达式。
            // 【为什么硬断言值】evaluate 失败时界面照样有一行（红色错误文本），只看行数会把失败当成功；
            // 这里要求两项都拿到非占位符的真值，否则直接判红。
            if (_first.Debug.IsPaused)
            {
                _first.Debug.WatchExpression = "sum";
                RunPumped(() => _first.Debug.AddWatchAsync());
                _first.Debug.WatchExpression = "sum * 2 + 1";
                RunPumped(() => _first.Debug.AddWatchAsync());

                var watches = _first.Debug.Watches;
                _note("debug watch: " + string.Join(" | ", watches.Select(item =>
                    $"{item.Expression}={item.Value}({item.Type}){(item.IsError ? " ERROR" : string.Empty)}")));

                if (watches.Count != 2)
                {
                    throw new InvalidOperationException($"监视项应为 2 条，实际 {watches.Count} 条。");
                }

                foreach (var watch in watches)
                {
                    if (watch.IsError || watch.Value.Length == 0 || watch.Value == "—")
                    {
                        throw new InvalidOperationException(
                            $"监视表达式 `{watch.Expression}` 没有拿到真实值：{watch.Value}。");
                    }
                }

                Capture(_window, _shell, Path.Combine(_directory, "arc-out-debug-watch.png"), dark: false, _note);
            }
        }

        public void CaptureDebugException()
        {
            // 异常中断（G4）：换成必抛除零异常的样例，先勾上「首次机会异常中断」再启动。
            // 【为什么硬断言文案】异常停下和断点停下在面板上长得一模一样，只验「停住了」会把
            // 「开关没生效、其实还停在入口断点」当成功；这里要求状态栏是异常文案、且输出区
            // 带着真实的异常类型，否则直接判红。
            if (_first.Debug.IsActive)
            {
                RunPumped(_first.StopDebugAsync);
            }

            _first.Code = ExceptionShotCode;
            _first.Debug.BreakOnThrow = true;
            // 上一段样例留下的监视表达式在新会话里必然求值失败（红色错误行），
            // 留着会让人以为异常中断本身出了问题：先清空，截图只讲这一件事。
            foreach (var watch in _first.Debug.Watches.ToArray())
            {
                _first.Debug.RemoveWatchCommand.Execute(watch);
            }

            RunPumped(() => _first.StartDebugAsync());
            WaitForDebugPause(_first);
            if (_first.Debug.IsPaused)
            {
                _first.Debug.ContinueCommand.Execute(null);
                var hitException = WaitForDebugStateText(
                    _first,
                    ArcLocalizationHub.Current?["Debug.State.PausedException"] ?? "已暂停（异常）");
                // 状态文案在拉调用栈之前就设好了，马上读会读到 frames=0 的假象：等栈先落地。
                for (var attempt = 0; attempt < 60 && _first.Debug.Frames.Count == 0; attempt++)
                {
                    Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(15);
                }

                // 输出区比状态文案更晚：异常详情是补问 exceptionInfo 才拿到的，轮询等它落地。
                var hasExceptionOutput = WaitForDebugOutput(_first, "DivideByZero");
                _note($"debug exception: hit={hitException}, state={_first.Debug.StateText}, "
                    + $"line={_first.Debug.ExecutionLine}, "
                    + $"frames={_first.Debug.Frames.Count}, locals={_first.Debug.Locals.Count}, "
                    + $"breakpoints={_first.Debug.Breakpoints.Count}, "
                    + $"output={_first.Debug.OutputText.Replace("\r", " ").Replace("\n", " / ")}");

                if (!hitException)
                {
                    throw new InvalidOperationException(
                        $"勾选「抛出异常时中断」后没有因异常暂停：实际状态「{_first.Debug.StateText}」。");
                }

                if (!hasExceptionOutput)
                {
                    throw new InvalidOperationException(
                        $"异常停下后输出区没有异常类型：{_first.Debug.OutputText}");
                }
            }

            Capture(_window, _shell, Path.Combine(_directory, "arc-out-debug-exception.png"), dark: false, _note);

            _first.Debug.BreakOnThrow = false;
        }

        public void CaptureDebugSetNextStatement()
        {
            // 设置下一语句（G2）：真机 netcoredbg 的 initialize 不声明 supportsGotoTargetsRequest，
            // 所以能力必须是 false、菜单必须置灰。这里顺着「还能点」的路径再调一次，
            // 要求它既不惊动会话也不改暂停态——这正是「传了请求但适配器 E_NOTIMPL」之外的第二道闸。
            if (_first.Debug.IsPaused)
            {
                var stateBefore = _first.Debug.StateText;
                var lineBefore = _first.Debug.ExecutionLine;
                var capability = _first.Debug.SupportsSetNextStatement;
                var enabled = _first.Debug.CanSetNextStatement;
                RunPumped(() => _first.Debug.SetNextStatementAsync(lineBefore + 1));
                _note($"debug set-next-statement: capability={capability}, enabled={enabled}, "
                    + $"state={_first.Debug.StateText}, line={_first.Debug.ExecutionLine}");

                if (capability || enabled)
                {
                    throw new InvalidOperationException(
                        "netcoredbg 不支持 gotoTargets，但「设置下一语句」被判定为可用（能力协商失效）。");
                }

                if (_first.Debug.StateText != stateBefore || _first.Debug.ExecutionLine != lineBefore)
                {
                    throw new InvalidOperationException(
                        $"不支持的操作改动了暂停态：状态「{stateBefore}」→「{_first.Debug.StateText}」，"
                        + $"行 {lineBefore} → {_first.Debug.ExecutionLine}。");
                }
            }
        }

        public void CaptureDebugOutputReceipt()
        {
            // 适配器输出区验收：本机 netcoredbg 的 stdio 转发不可靠（实测 reading error），
            // 输出区最高频的真实内容其实是「启动失败回执」。用环境变量把适配器指到一个
            // 假文件，走真实的 ReportFailure 链路——错误行染红、行数徽标、复制/清空都有得验。
            if (_first.Debug.IsActive)
            {
                RunPumped(_first.StopDebugAsync);
            }

            var badAdapter = Path.Combine(Path.GetTempPath(), $"lp-shot-bad-adapter-{Guid.NewGuid():N}.exe");
            File.WriteAllText(badAdapter, "this is not a debug adapter");
            var previousAdapterPath = Environment.GetEnvironmentVariable("LINQCODE_NETCOREDBG_PATH");
            Environment.SetEnvironmentVariable("LINQCODE_NETCOREDBG_PATH", badAdapter);
            try
            {
                RunPumped(() => _first.StartDebugAsync());
                _first.Debug.FlushOutput();
                _note($"debug failure receipt: state={_first.Debug.StateText}, status={_first.StatusText}"
                    + $", hasOutput={_first.Debug.HasOutput}, lines={_first.Debug.OutputLines.Count}");
                Capture(_window, _shell, Path.Combine(_directory, "arc-out-debug-output.png"), dark: false, _note);
            }
            finally
            {
                Environment.SetEnvironmentVariable("LINQCODE_NETCOREDBG_PATH", previousAdapterPath);
                try
                {
                    File.Delete(badAdapter);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
