using System.Text;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Debugging;
using LinqCode.Arc.Services.Documents;
using LinqCode.Arc.Services.Mvvm;

namespace LinqCode.Arc.Services.Debugging;

public sealed partial class ArcDebugController
{
    public string OutputText
    {
        get => _outputText;
        private set => SetProperty(ref _outputText, value);
    }

    /// <summary>按行拆好的输出视图；错误行带标记，界面据此染色。与 <see cref="OutputText"/> 同步刷新。</summary>
    public IReadOnlyList<DebugOutputLine> OutputLines { get; private set; } = [];

    public bool HasOutput => _outputText.Length > 0;

    /// <summary>
    /// 把调试启动失败的原因写进「调试」页的适配器输出。
    /// <para>
    /// 文档层在 <see cref="ArcDocument.StartDebugAsync"/> 一开始就把输出面板切到调试页，
    /// 所以失败回执必须落在这里；只塞进结果页会被切走的页签藏住，用户看到的是空白调试面板。
    /// </para>
    /// </summary>
    public void ReportFailure(string message) => AppendOutput(message);

    private void OnOutput(object? sender, DebugOutputEventArgs e) => _post(() => AppendOutput(e.Text));

    /// <summary>输出合并窗口：窗口内的多条输出合并成一次全量刷新，避免每条都整段重绑。</summary>
    private static readonly TimeSpan OutputFlushWindow = TimeSpan.FromMilliseconds(50);

    private void AppendOutput(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        bool startedPump;
        lock (_outputLock)
        {
            _output.Append(text);
            if (_output.Length > OutputLimit)
            {
                _output.Remove(0, _output.Length - OutputLimit);
            }

            _outputDirty = true;
            startedPump = ArmOutputFlushLocked();
        }

        if (!startedPump)
        {
            return;
        }

        // 刷新泵：窗口期满取一次快照；期间的新输出只置脏位，由泵循环继续收割。
        // 快照在后台线程生成，但绑定属性必须切回界面线程写——WPF 版用 Dispatcher.Post，
        // Arc 用组合根注入的 post。直接在这里写会让 Avalonia 抛跨线程异常，
        // 而这里又是在无人 await 的 Task.Run 里，异常被吞掉后调试输出区永远空白。
        _ = Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(OutputFlushWindow).ConfigureAwait(false);
                string? text = null;
                lock (_outputLock)
                {
                    if (!_outputDirty)
                    {
                        _outputFlushArmed = false;
                        break;
                    }

                    _outputDirty = false;
                    text = _output.ToString();
                }

                var snapshot = text!;
                _post(() => SetOutputSnapshot(snapshot));
            }
        });
    }

    /// <summary>必须在 <see cref="_outputLock"/> 内调用。返回 true 表示本次调用负责启动泵。</summary>
    private bool ArmOutputFlushLocked()
    {
        if (_outputFlushArmed)
        {
            return false;
        }

        _outputFlushArmed = true;
        return true;
    }

    /// <summary>
    /// 立即收割脏输出（不等 50ms 合并窗口）。单测的确定性时序点：
    /// 与刷新泵并发时最多多做一次通知，无副作用。
    /// </summary>
    internal void FlushOutput()
    {
        string? text;
        lock (_outputLock)
        {
            if (!_outputDirty)
            {
                return;
            }

            _outputDirty = false;
            text = _output.ToString();
        }

        // 与刷新泵同构：收割可以发生在任意线程，写绑定属性一律切回界面线程。
        var snapshot = text!;
        _post(() => SetOutputSnapshot(snapshot));
    }

    /// <summary>输出快照的唯一落地口：文本与拆好的行列表必须同时换，界面才不会各显示一半。</summary>
    private void SetOutputSnapshot(string snapshot)
    {
        OutputText = snapshot;
        OutputLines = BuildOutputLines(snapshot);
        RaisePropertyChanged(nameof(OutputLines));
        RaisePropertyChanged(nameof(HasOutput));
    }

    /// <summary>把整段输出拆成带错误标记的行；内部测试直接喂文本，不等真实会话。</summary>
    internal static IReadOnlyList<DebugOutputLine> BuildOutputLines(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        // stdout 可能混 \r\n：按 \n 拆再把行尾 \r 去掉。末尾换行不产生空行（Split 的尾巴空串丢掉）。
        var raw = text.Split('\n');
        if (raw.Length > 0 && raw[^1].Length == 0)
        {
            raw = raw[..^1];
        }

        var lines = new List<DebugOutputLine>(raw.Length);
        foreach (var candidate in raw)
        {
            var line = candidate.TrimEnd('\r');
            lines.Add(new DebugOutputLine(line, IsErrorLine(line)));
        }

        return lines.Count > OutputLineLimit
            ? lines.GetRange(lines.Count - OutputLineLimit, OutputLineLimit)
            : lines;
    }

    /// <summary>启动失败、异常与编译错误的关键词；程序自己打印同款字样也会被染红，宁可多提示。</summary>
    private static bool IsErrorLine(string line) =>
        line.Contains("异常", StringComparison.Ordinal)
        || line.Contains("错误", StringComparison.Ordinal)
        || line.Contains("失败", StringComparison.Ordinal)
        || line.Contains("未找到", StringComparison.Ordinal)
        || line.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase)
        || line.Contains("error CS", StringComparison.OrdinalIgnoreCase)
        || line.Contains("Failed", StringComparison.OrdinalIgnoreCase)
        || line.Contains("Error", StringComparison.Ordinal);

    private void ClearOutput()
    {
        lock (_outputLock)
        {
            _output.Clear();
            _outputDirty = false;
        }

        OutputText = string.Empty;
        OutputLines = [];
        RaisePropertyChanged(nameof(OutputLines));
        RaisePropertyChanged(nameof(HasOutput));
    }
}
