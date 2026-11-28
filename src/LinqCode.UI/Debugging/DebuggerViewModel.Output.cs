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
    public string OutputText
    {
        get => _outputText;
        private set => SetProperty(ref _outputText, value);
    }

    /// <summary>输出合并窗口：窗口内多条输出合并成一次全量刷新，避免每条输出都整段重绑（O(n²)）。</summary>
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
            if (_outputFlushArmed)
            {
                startedPump = false;
            }
            else
            {
                _outputFlushArmed = true;
                startedPump = true;
            }
        }

        if (!startedPump)
        {
            return;
        }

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

                // 刷新走调度器（绑定目标在 UI 线程），快照在后台线程生成。
                Post(() => OutputText = text!);
            }
        });
    }

    /// <summary>立即收割脏输出（不等合并窗口）；单测的确定性时序点。</summary>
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

        Post(() => OutputText = text!);
    }

    private void ClearOutput()
    {
        lock (_outputLock)
        {
            _output.Clear();
            _outputDirty = false;
        }

        OutputText = string.Empty;
    }
}
