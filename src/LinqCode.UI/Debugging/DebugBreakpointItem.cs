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
    public DebugBreakpointItem(int line, bool verified, string? message)
    {
        Line = line;
        Verified = verified;
        Message = message;
    }

    public int Line { get; }

    public bool Verified { get; }

    public string? Message { get; }

    public string Display => Verified ? $"● {Line}" : $"○ {Line}";

    public string? ToolTip => Message;
}

/// <summary>调试面板里的一行源码；IsCurrent 供当前执行行高亮。</summary>
