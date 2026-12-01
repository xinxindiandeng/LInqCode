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

public sealed class DebugBreakpointItem
{
    public DebugBreakpointItem(int line, bool verified, string? message, bool enabled = true)
    {
        Line = line;
        Verified = verified;
        Message = message;
        Enabled = enabled;
    }

    public int Line { get; }

    public bool Verified { get; }

    public string? Message { get; }

    /// <summary>false 表示被「禁用全部断点」挂起：仍列出但不参与调试。</summary>
    public bool Enabled { get; }

    public string Display => Enabled ? Verified ? $"● {Line}" : $"○ {Line}" : $"⊘ {Line}";

    public string? ToolTip => Message;
}

/// <summary>调试面板里的一行源码；IsCurrent 供当前执行行高亮。</summary>
